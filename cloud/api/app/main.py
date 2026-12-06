from datetime import datetime, timezone
import secrets
import uuid
from typing import Any
from fastapi import FastAPI, Header, HTTPException
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel, Field

from app.licensing_crypto import Ed25519LicenseIssuer
from app.payment_gateway import MockPaymentGateway, IPaymentGateway

app = FastAPI(title="Aria Cloud API", version="1.0.0")
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_methods=["*"],
    allow_headers=["*"],
)

issuer = Ed25519LicenseIssuer()
gateways: dict[str, IPaymentGateway] = {"MOCK": MockPaymentGateway()}

# Multi-tenant store (replace with SQLAlchemy 2.0 asyncpg session in production deployment)
TENANTS: dict[str, dict[str, Any]] = {}          # tenant_id -> tenant
TENANT_BY_SLUG: dict[str, str] = {}              # slug -> tenant_id
TENANT_BY_SYNC_KEY: dict[str, str] = {}          # sync_api_key -> tenant_id
LICENSES: dict[str, dict[str, Any]] = {}         # license_key -> record
CATALOG_ITEMS: dict[str, dict[int, dict[str, Any]]] = {}  # tenant_id -> {local_id: item}
APPLIED_OUTBOX: dict[str, set[int]] = {}         # tenant_id -> set(outbox_id)
OTP_STORE: dict[str, str] = {}                   # phone -> otp
CLOUD_ORDERS: dict[str, dict[str, Any]] = {}     # order_id -> order
PAYMENT_TXS: dict[str, dict[str, Any]] = {}      # authority -> tx
SYNC_EVENTS: dict[str, list[dict[str, Any]]] = {}  # tenant_id -> ordered events


# ── Schemas ────────────────────────────────────────────────────
class CreateTenantRequest(BaseModel):
    slug: str
    name: str
    phone: str = ""
    address: str = ""
    online_ordering_enabled: bool = True
    tax_rate: float = 10.0


class IssueLicenseRequest(BaseModel):
    customer_name: str
    edition: str = "COMMERCIAL"
    modules: list[str] = Field(default_factory=lambda: ["Core"])
    max_waiter_devices: int = 5
    expires_at: str | None = None
    hw_hashes: list[str] | None = None  # If provided -> signs offline immediately


class OnlineActivateRequest(BaseModel):
    license_key: str
    hw_hashes: list[str]
    app_version: str = "1.0.0"


class SyncPushEvent(BaseModel):
    outbox_id: int
    event_type: str
    aggregate_id: str
    payload_json: dict[str, Any] | str


class SyncPushRequest(BaseModel):
    events: list[SyncPushEvent]


class RequestOtpBody(BaseModel):
    phone: str


class VerifyOtpBody(BaseModel):
    phone: str
    code: str


class CreateOnlineOrderItem(BaseModel):
    local_id: int
    quantity: int = 1


class CreateOnlineOrderRequest(BaseModel):
    customer_phone: str
    customer_name: str
    order_type: str = "TAKEAWAY"  # DINE_IN_QR, TAKEAWAY, DELIVERY
    table_number: str | None = None
    delivery_address: str | None = None
    payment_method: str = "ONLINE_GATEWAY"  # ONLINE_GATEWAY, PAY_AT_COUNTER, CASH_ON_DELIVERY
    gateway_provider: str = "MOCK"
    items: list[CreateOnlineOrderItem]


def _resolve_sync_tenant(authorization: str | None) -> str:
    if not authorization or not authorization.startswith("Bearer "):
        raise HTTPException(status_code=401, detail="کلید همگام‌سازی ارسال نشده است.")
    key = authorization[7:].strip()
    tenant_id = TENANT_BY_SYNC_KEY.get(key)
    if not tenant_id:
        raise HTTPException(status_code=401, detail="کلید همگام‌سازی نامعتبر است.")
    return tenant_id


@app.get("/api/v1/health")
async def health() -> dict[str, str]:
    return {"status": "ok", "service": "aria-cloud-api", "license_public_key": issuer.public_key_base64}


# ── Vendor Panel: Tenants & Modular Ed25519 Licensing ──────────
@app.post("/api/v1/vendor/tenants", status_code=201)
async def create_tenant(req: CreateTenantRequest) -> dict[str, Any]:
    slug = req.slug.strip().lower()
    if slug in TENANT_BY_SLUG:
        raise HTTPException(status_code=409, detail="این اسلاگ قبلاً ثبت شده است.")

    tenant_id = str(uuid.uuid4())
    sync_key = f"aria_sync_{secrets.token_urlsafe(24)}"
    tenant = {
        "id": tenant_id,
        "slug": slug,
        "name": req.name.strip(),
        "phone": req.phone,
        "address": req.address,
        "online_ordering_enabled": req.online_ordering_enabled,
        "tax_rate": req.tax_rate,
        "sync_api_key": sync_key,
        "last_sync_at": None,
        "created_at": datetime.now(timezone.utc).isoformat(),
    }
    TENANTS[tenant_id] = tenant
    TENANT_BY_SLUG[slug] = tenant_id
    TENANT_BY_SYNC_KEY[sync_key] = tenant_id
    CATALOG_ITEMS[tenant_id] = {}
    APPLIED_OUTBOX[tenant_id] = set()
    SYNC_EVENTS[tenant_id] = []
    return tenant


@app.get("/api/v1/vendor/tenants")
async def list_tenants() -> list[dict[str, Any]]:
    return list(TENANTS.values())


@app.post("/api/v1/vendor/licenses", status_code=201)
async def issue_license(req: IssueLicenseRequest) -> dict[str, Any]:
    license_id = str(uuid.uuid4())
    license_key = f"ARIA-{secrets.token_hex(2).upper()}-{secrets.token_hex(2).upper()}-{secrets.token_hex(2).upper()}"
    modules = list(dict.fromkeys(["Core", *req.modules]))
    issued_at = datetime.now(timezone.utc).isoformat()

    signed_blob: str | None = None
    if req.hw_hashes:
        payload = {
            "license_id": license_id,
            "customer_name": req.customer_name,
            "edition": req.edition,
            "hw_hashes": req.hw_hashes,
            "modules": modules,
            "issued_at": issued_at,
            "expires_at": req.expires_at,
            "max_waiter_devices": req.max_waiter_devices,
            "signature_version": 1,
        }
        signed_blob = issuer.sign_payload(payload)

    record = {
        "license_id": license_id,
        "license_key": license_key,
        "customer_name": req.customer_name,
        "edition": req.edition,
        "modules": modules,
        "max_waiter_devices": req.max_waiter_devices,
        "issued_at": issued_at,
        "expires_at": req.expires_at,
        "hw_hashes": req.hw_hashes,
        "signed_blob": signed_blob,
        "status": "ACTIVE",
    }
    LICENSES[license_key] = record
    return record


@app.post("/api/v1/licensing/activate")
async def activate_license_online(req: OnlineActivateRequest) -> dict[str, Any]:
    rec = LICENSES.get(req.license_key.strip().upper())
    if not rec or rec["status"] != "ACTIVE":
        raise HTTPException(status_code=404, detail="کلید لایسنس یافت نشد یا غیرفعال است.")

    if rec["hw_hashes"] and rec["hw_hashes"] != req.hw_hashes:
        raise HTTPException(status_code=409, detail="این کلید لایسنس قبلاً روی سیستم دیگری فعال شده است.")

    rec["hw_hashes"] = req.hw_hashes
    payload = {
        "license_id": rec["license_id"],
        "customer_name": rec["customer_name"],
        "edition": rec["edition"],
        "hw_hashes": req.hw_hashes,
        "modules": rec["modules"],
        "issued_at": rec["issued_at"],
        "expires_at": rec["expires_at"],
        "max_waiter_devices": rec["max_waiter_devices"],
        "signature_version": 1,
    }
    rec["signed_blob"] = issuer.sign_payload(payload)
    return {"signed_blob": rec["signed_blob"], "license_id": rec["license_id"]}


# ── Desktop ⇄ Cloud Sync Endpoints ─────────────────────────────
@app.post("/api/v1/sync/push")
async def sync_push(req: SyncPushRequest, authorization: str | None = Header(default=None)) -> dict[str, Any]:
    tenant_id = _resolve_sync_tenant(authorization)
    acks = []
    for ev in req.events:
        if ev.outbox_id in APPLIED_OUTBOX[tenant_id]:
            acks.append({"outbox_id": ev.outbox_id, "status": "IGNORED"})
            continue

        payload = ev.payload_json if isinstance(ev.payload_json, dict) else {}
        if ev.event_type == "MENU_ITEM_UPSERTED" and "local_id" in payload:
            CATALOG_ITEMS[tenant_id][int(payload["local_id"])] = payload
        elif ev.event_type == "ORDER_STATUS_UPDATED" and "cloud_order_id" in payload:
            order = CLOUD_ORDERS.get(payload["cloud_order_id"])
            if order and order["tenant_id"] == tenant_id:
                order["status"] = payload["status"]

        APPLIED_OUTBOX[tenant_id].add(ev.outbox_id)
        acks.append({"outbox_id": ev.outbox_id, "status": "APPLIED"})

    TENANTS[tenant_id]["last_sync_at"] = datetime.now(timezone.utc).isoformat()
    return {"acks": acks}


@app.get("/api/v1/sync/pull")
async def sync_pull(after_seq: int = 0, limit: int = 50, authorization: str | None = Header(default=None)) -> dict[str, Any]:
    tenant_id = _resolve_sync_tenant(authorization)
    events = [e for e in SYNC_EVENTS[tenant_id] if e["sequence_id"] > after_seq][:limit]
    return {"events": events}


# ── Public Digital QR Menu, OTP Auth, Online Orders & Gateway ──
@app.get("/api/v1/public/{slug}/menu")
async def get_public_menu(slug: str) -> dict[str, Any]:
    tenant_id = TENANT_BY_SLUG.get(slug.lower())
    if not tenant_id:
        raise HTTPException(status_code=404, detail="رستوران یافت نشد.")
    tenant = TENANTS[tenant_id]
    items = [it for it in CATALOG_ITEMS[tenant_id].values() if it.get("is_available", True)]
    return {
        "restaurant": {"name": tenant["name"], "phone": tenant["phone"], "address": tenant["address"]},
        "online_ordering_enabled": tenant["online_ordering_enabled"],
        "tax_rate": tenant["tax_rate"],
        "items": items,
    }


@app.post("/api/v1/public/auth/request-otp")
async def request_otp(req: RequestOtpBody) -> dict[str, str]:
    code = f"{secrets.randbelow(90000) + 10000}"
    OTP_STORE[req.phone.strip()] = code
    return {"status": "sent", "debug_otp": code}


@app.post("/api/v1/public/auth/verify-otp")
async def verify_otp(req: VerifyOtpBody) -> dict[str, Any]:
    expected = OTP_STORE.get(req.phone.strip())
    if not expected or expected != req.code.strip():
        raise HTTPException(status_code=401, detail="کد تایید نادرست است.")
    OTP_STORE.pop(req.phone.strip(), None)
    return {"verified": True, "phone": req.phone.strip(), "customer_token": secrets.token_urlsafe(24)}


@app.post("/api/v1/public/{slug}/orders", status_code=201)
async def create_online_order(slug: str, req: CreateOnlineOrderRequest) -> dict[str, Any]:
    tenant_id = TENANT_BY_SLUG.get(slug.lower())
    if not tenant_id:
        raise HTTPException(status_code=404, detail="رستوران یافت نشد.")
    tenant = TENANTS[tenant_id]
    if not tenant["online_ordering_enabled"]:
        raise HTTPException(status_code=403, detail="سفارش آنلاین برای این رستوران غیرفعال است.")

    subtotal = 0
    order_items = []
    for line in req.items:
        item = CATALOG_ITEMS[tenant_id].get(line.local_id)
        if not item:
            raise HTTPException(status_code=400, detail=f"آیتم {line.local_id} در منو یافت نشد.")
        line_total = int(item["price"]) * line.quantity
        subtotal += line_total
        order_items.append({"local_id": line.local_id, "name": item["name"], "quantity": line.quantity, "line_total": line_total})

    tax_amount = round(subtotal * float(tenant["tax_rate"]) / 100)
    total_amount = subtotal + tax_amount
    order_id = str(uuid.uuid4())
    order_code = f"ON-{secrets.randbelow(900000) + 100000}"

    is_gateway = req.payment_method == "ONLINE_GATEWAY"
    order = {
        "id": order_id,
        "tenant_id": tenant_id,
        "order_code": order_code,
        "customer_phone": req.customer_phone,
        "customer_name": req.customer_name,
        "order_type": req.order_type,
        "table_number": req.table_number,
        "delivery_address": req.delivery_address,
        "subtotal": subtotal,
        "tax_amount": tax_amount,
        "total_amount": total_amount,
        "payment_method": req.payment_method,
        "payment_status": "PENDING" if is_gateway else "UNPAID",
        "status": "PENDING_PAYMENT" if is_gateway else "PENDING_ACCEPTANCE",
        "items": order_items,
        "created_at": datetime.now(timezone.utc).isoformat(),
    }
    CLOUD_ORDERS[order_id] = order

    payment_url: str | None = None
    if is_gateway:
        gw = gateways.get(req.gateway_provider.upper())
        if not gw:
            raise HTTPException(status_code=400, detail="درگاه پرداخت پشتیبانی نمی‌شود.")
        init_res = await gw.initiate(total_amount, f"/api/v1/public/payments/callback/{gw.provider}", f"سفارش {order_code}")
        PAYMENT_TXS[init_res.authority] = {
            "tenant_id": tenant_id,
            "order_id": order_id,
            "provider": gw.provider,
            "amount": total_amount,
            "status": "INITIATED",
        }
        payment_url = init_res.payment_url
    else:
        _append_sync_event(tenant_id, "ONLINE_ORDER_CREATED", order)

    return {"order": order, "payment_url": payment_url}


@app.get("/api/v1/public/payments/callback/{provider}")
async def payment_callback(provider: str, Authority: str, Status: str = "OK") -> dict[str, Any]:
    tx = PAYMENT_TXS.get(Authority)
    if not tx:
        raise HTTPException(status_code=404, detail="تراکنش پرداخت یافت نشد.")

    order = CLOUD_ORDERS[tx["order_id"]]
    if Status != "OK":
        tx["status"] = "FAILED"
        order["payment_status"] = "FAILED"
        return {"verified": False, "order_code": order["order_code"]}

    gw = gateways[provider.upper()]
    verify = await gw.verify(tx["amount"], Authority)
    if not verify.verified:
        tx["status"] = "FAILED"
        order["payment_status"] = "FAILED"
        return {"verified": False, "error": verify.error}

    tx["status"] = "VERIFIED"
    tx["ref_id"] = verify.ref_id
    order["payment_status"] = "PAID"
    order["status"] = "PENDING_ACCEPTANCE"

    # Only push to restaurant desktop AFTER verified online payment!
    _append_sync_event(tx["tenant_id"], "ONLINE_ORDER_CREATED", order)
    return {"verified": True, "ref_id": verify.ref_id, "order_code": order["order_code"], "status": order["status"]}


@app.get("/api/v1/public/{slug}/orders/{order_code}")
async def track_online_order(slug: str, order_code: str) -> dict[str, Any]:
    tenant_id = TENANT_BY_SLUG.get(slug.lower())
    for o in CLOUD_ORDERS.values():
        if o["tenant_id"] == tenant_id and o["order_code"] == order_code:
            return o
    raise HTTPException(status_code=404, detail="سفارش یافت نشد.")


def _append_sync_event(tenant_id: str, event_type: str, payload: dict[str, Any]) -> None:
    seq = len(SYNC_EVENTS[tenant_id]) + 1
    SYNC_EVENTS[tenant_id].append({
        "sequence_id": seq,
        "cloud_event_id": str(uuid.uuid4()),
        "event_type": event_type,
        "payload": payload,
        "created_at": datetime.now(timezone.utc).isoformat(),
    })
