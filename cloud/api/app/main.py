from contextlib import asynccontextmanager
from datetime import datetime, timezone
import os
import secrets
import uuid
from typing import Any
from fastapi import Depends, FastAPI, Header, HTTPException
from fastapi.middleware.cors import CORSMiddleware
import httpx
from pydantic import BaseModel, Field
from sqlalchemy import select
from sqlalchemy.ext.asyncio import AsyncSession

from app.db import (
    AppliedOutboxModel,
    CatalogItemModel,
    CloudOrderModel,
    LicenseModel,
    PaymentTxModel,
    SessionLocal,
    SyncEventModel,
    TenantModel,
    init_db,
)
from app.licensing_crypto import Ed25519LicenseIssuer
from app.payment_gateway import IPaymentGateway, MockPaymentGateway


@asynccontextmanager
async def lifespan(_: FastAPI):
    await init_db()
    yield


app = FastAPI(title="Aria Cloud API", version="1.0.0", lifespan=lifespan)
app.add_middleware(CORSMiddleware, allow_origins=["*"], allow_methods=["*"], allow_headers=["*"])

issuer = Ed25519LicenseIssuer()
gateways: dict[str, IPaymentGateway] = {"MOCK": MockPaymentGateway()}
OTP_STORE: dict[str, str] = {}


async def get_db():
    async with SessionLocal() as session:
        yield session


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
    hw_hashes: list[str] | None = None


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
    order_type: str = "TAKEAWAY"
    table_number: str | None = None
    delivery_address: str | None = None
    payment_method: str = "ONLINE_GATEWAY"
    gateway_provider: str = "MOCK"
    items: list[CreateOnlineOrderItem]


async def _resolve_sync_tenant(db: AsyncSession, authorization: str | None) -> TenantModel:
    if not authorization or not authorization.startswith("Bearer "):
        raise HTTPException(status_code=401, detail="کلید همگام‌سازی ارسال نشده است.")
    key = authorization[7:].strip()
    tenant = (await db.execute(select(TenantModel).where(TenantModel.sync_api_key == key))).scalar_one_or_none()
    if not tenant:
        raise HTTPException(status_code=401, detail="کلید همگام‌سازی نامعتبر است.")
    return tenant


@app.get("/api/v1/health")
async def health() -> dict[str, str]:
    return {"status": "ok", "service": "aria-cloud-api", "license_public_key": issuer.public_key_base64}


@app.post("/api/v1/vendor/tenants", status_code=201)
async def create_tenant(req: CreateTenantRequest, db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    slug = req.slug.strip().lower()
    if (await db.execute(select(TenantModel).where(TenantModel.slug == slug))).scalar_one_or_none():
        raise HTTPException(status_code=409, detail="این اسلاگ قبلاً ثبت شده است.")

    t = TenantModel(
        id=str(uuid.uuid4()),
        slug=slug,
        name=req.name.strip(),
        phone=req.phone,
        address=req.address,
        online_ordering_enabled=req.online_ordering_enabled,
        tax_rate=req.tax_rate,
        sync_api_key=f"aria_sync_{secrets.token_urlsafe(24)}",
    )
    db.add(t)
    await db.commit()
    return {
        "id": t.id, "slug": t.slug, "name": t.name, "phone": t.phone, "address": t.address,
        "online_ordering_enabled": t.online_ordering_enabled, "tax_rate": t.tax_rate,
        "sync_api_key": t.sync_api_key, "last_sync_at": t.last_sync_at,
    }


@app.get("/api/v1/vendor/tenants")
async def list_tenants(db: AsyncSession = Depends(get_db)) -> list[dict[str, Any]]:
    rows = (await db.execute(select(TenantModel))).scalars().all()
    return [{"id": t.id, "slug": t.slug, "name": t.name, "online_ordering_enabled": t.online_ordering_enabled, "last_sync_at": t.last_sync_at} for t in rows]


@app.post("/api/v1/vendor/licenses", status_code=201)
async def issue_license(req: IssueLicenseRequest, db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    license_id = str(uuid.uuid4())
    license_key = f"ARIA-{secrets.token_hex(2).upper()}-{secrets.token_hex(2).upper()}-{secrets.token_hex(2).upper()}"
    modules = list(dict.fromkeys(["Core", *req.modules]))
    issued_at = datetime.now(timezone.utc).isoformat()

    signed_blob: str | None = None
    if req.hw_hashes:
        signed_blob = issuer.sign_payload({
            "license_id": license_id, "customer_name": req.customer_name, "edition": req.edition,
            "hw_hashes": req.hw_hashes, "modules": modules, "issued_at": issued_at,
            "expires_at": req.expires_at, "max_waiter_devices": req.max_waiter_devices, "signature_version": 1,
        })

    rec = LicenseModel(
        license_key=license_key, license_id=license_id, customer_name=req.customer_name,
        edition=req.edition, modules_json=modules, hw_hashes_json=req.hw_hashes,
        max_waiter_devices=req.max_waiter_devices, issued_at=issued_at,
        expires_at=req.expires_at, signed_blob=signed_blob, status="ACTIVE",
    )
    db.add(rec)
    await db.commit()
    return {"license_id": license_id, "license_key": license_key, "modules": modules, "signed_blob": signed_blob, "status": "ACTIVE"}


@app.post("/api/v1/licensing/activate")
async def activate_license_online(req: OnlineActivateRequest, db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    rec = (await db.execute(select(LicenseModel).where(LicenseModel.license_key == req.license_key.strip().upper()))).scalar_one_or_none()
    if not rec or rec.status != "ACTIVE":
        raise HTTPException(status_code=404, detail="کلید لایسنس یافت نشد یا غیرفعال است.")
    if rec.hw_hashes_json and rec.hw_hashes_json != req.hw_hashes:
        raise HTTPException(status_code=409, detail="این کلید لایسنس قبلاً روی سیستم دیگری فعال شده است.")

    rec.hw_hashes_json = req.hw_hashes
    rec.signed_blob = issuer.sign_payload({
        "license_id": rec.license_id, "customer_name": rec.customer_name, "edition": rec.edition,
        "hw_hashes": req.hw_hashes, "modules": rec.modules_json, "issued_at": rec.issued_at,
        "expires_at": rec.expires_at, "max_waiter_devices": rec.max_waiter_devices, "signature_version": 1,
    })
    await db.commit()
    return {"signed_blob": rec.signed_blob, "license_id": rec.license_id}


@app.post("/api/v1/sync/push")
async def sync_push(req: SyncPushRequest, authorization: str | None = Header(default=None), db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    tenant = await _resolve_sync_tenant(db, authorization)
    acks = []
    for ev in req.events:
        exists = (await db.execute(
            select(AppliedOutboxModel).where(AppliedOutboxModel.tenant_id == tenant.id, AppliedOutboxModel.outbox_id == ev.outbox_id)
        )).scalar_one_or_none()
        if exists:
            acks.append({"outbox_id": ev.outbox_id, "status": "IGNORED"})
            continue

        payload = ev.payload_json if isinstance(ev.payload_json, dict) else {}
        if ev.event_type == "MENU_ITEM_UPSERTED" and "local_id" in payload:
            local_id = int(payload["local_id"])
            item = (await db.execute(
                select(CatalogItemModel).where(CatalogItemModel.tenant_id == tenant.id, CatalogItemModel.local_id == local_id)
            )).scalar_one_or_none()
            if item:
                item.name = payload["name"]
                item.price = int(payload["price"])
                item.is_available = bool(payload.get("is_available", True))
                item.extra_json = payload
            else:
                db.add(CatalogItemModel(
                    tenant_id=tenant.id, local_id=local_id, name=payload["name"],
                    price=int(payload["price"]), is_available=bool(payload.get("is_available", True)), extra_json=payload,
                ))
        elif ev.event_type == "ORDER_STATUS_UPDATED" and "cloud_order_id" in payload:
            order = (await db.execute(
                select(CloudOrderModel).where(CloudOrderModel.id == payload["cloud_order_id"], CloudOrderModel.tenant_id == tenant.id)
            )).scalar_one_or_none()
            if order:
                order.status = payload["status"]

        db.add(AppliedOutboxModel(tenant_id=tenant.id, outbox_id=ev.outbox_id))
        acks.append({"outbox_id": ev.outbox_id, "status": "APPLIED"})

    tenant.last_sync_at = datetime.now(timezone.utc)
    await db.commit()
    return {"acks": acks}


@app.get("/api/v1/sync/pull")
async def sync_pull(after_seq: int = 0, limit: int = 50, authorization: str | None = Header(default=None), db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    tenant = await _resolve_sync_tenant(db, authorization)
    rows = (await db.execute(
        select(SyncEventModel)
        .where(SyncEventModel.tenant_id == tenant.id, SyncEventModel.sequence_id > after_seq)
        .order_by(SyncEventModel.sequence_id)
        .limit(limit)
    )).scalars().all()
    return {
        "events": [
            {"sequence_id": e.sequence_id, "cloud_event_id": e.cloud_event_id, "event_type": e.event_type, "payload": e.payload_json, "created_at": e.created_at.isoformat()}
            for e in rows
        ]
    }


@app.get("/api/v1/public/{slug}/menu")
async def get_public_menu(slug: str, db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    tenant = (await db.execute(select(TenantModel).where(TenantModel.slug == slug.lower()))).scalar_one_or_none()
    if not tenant:
        raise HTTPException(status_code=404, detail="رستوران یافت نشد.")
    items = (await db.execute(
        select(CatalogItemModel).where(CatalogItemModel.tenant_id == tenant.id, CatalogItemModel.is_available == True)  # noqa: E712
    )).scalars().all()
    return {
        "restaurant": {"name": tenant.name, "phone": tenant.phone, "address": tenant.address},
        "online_ordering_enabled": tenant.online_ordering_enabled,
        "tax_rate": tenant.tax_rate,
        "items": [{"local_id": i.local_id, "name": i.name, "price": i.price, "is_available": i.is_available} for i in items],
    }


@app.post("/api/v1/public/auth/request-otp")
async def request_otp(req: RequestOtpBody) -> dict[str, str]:
    code = f"{secrets.randbelow(90000) + 10000}"
    OTP_STORE[req.phone.strip()] = code
    api_key = os.getenv("KAVENEGAR_API_KEY")
    if api_key:
        async with httpx.AsyncClient(timeout=10) as hc:
            await hc.post(f"https://api.kavenegar.com/v1/{api_key}/verify/lookup.json",
                          data={"receptor": req.phone.strip(), "token": code, "template": os.getenv("KAVENEGAR_OTP_TEMPLATE", "ariaotp")})
    return {"status": "sent", "debug_otp": code}


@app.post("/api/v1/public/auth/verify-otp")
async def verify_otp(req: VerifyOtpBody) -> dict[str, Any]:
    expected = OTP_STORE.get(req.phone.strip())
    if not expected or expected != req.code.strip():
        raise HTTPException(status_code=401, detail="کد تایید نادرست است.")
    OTP_STORE.pop(req.phone.strip(), None)
    return {"verified": True, "phone": req.phone.strip(), "customer_token": secrets.token_urlsafe(24)}


@app.post("/api/v1/public/{slug}/orders", status_code=201)
async def create_online_order(slug: str, req: CreateOnlineOrderRequest, db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    tenant = (await db.execute(select(TenantModel).where(TenantModel.slug == slug.lower()))).scalar_one_or_none()
    if not tenant:
        raise HTTPException(status_code=404, detail="رستوران یافت نشد.")
    if not tenant.online_ordering_enabled:
        raise HTTPException(status_code=403, detail="سفارش آنلاین برای این رستوران غیرفعال است.")

    subtotal = 0
    order_items = []
    for line in req.items:
        item = (await db.execute(
            select(CatalogItemModel).where(CatalogItemModel.tenant_id == tenant.id, CatalogItemModel.local_id == line.local_id)
        )).scalar_one_or_none()
        if not item:
            raise HTTPException(status_code=400, detail=f"آیتم {line.local_id} در منو یافت نشد.")
        line_total = int(item.price) * line.quantity
        subtotal += line_total
        order_items.append({"local_id": line.local_id, "name": item.name, "quantity": line.quantity, "line_total": line_total})

    tax_amount = round(subtotal * float(tenant.tax_rate) / 100)
    total_amount = subtotal + tax_amount
    order_id = str(uuid.uuid4())
    order_code = f"ON-{secrets.randbelow(900000) + 100000}"
    is_gateway = req.payment_method == "ONLINE_GATEWAY"

    order = CloudOrderModel(
        id=order_id, tenant_id=tenant.id, order_code=order_code,
        customer_phone=req.customer_phone, customer_name=req.customer_name,
        order_type=req.order_type, table_number=req.table_number, delivery_address=req.delivery_address,
        subtotal=subtotal, tax_amount=tax_amount, total_amount=total_amount,
        payment_method=req.payment_method,
        payment_status="PENDING" if is_gateway else "UNPAID",
        status="PENDING_PAYMENT" if is_gateway else "PENDING_ACCEPTANCE",
        items_json=order_items,
    )
    db.add(order)

    payment_url: str | None = None
    if is_gateway:
        gw = gateways.get(req.gateway_provider.upper())
        if not gw:
            raise HTTPException(status_code=400, detail="درگاه پرداخت پشتیبانی نمی‌شود.")
        init_res = await gw.initiate(total_amount, f"/api/v1/public/payments/callback/{gw.provider}", f"سفارش {order_code}")
        db.add(PaymentTxModel(authority=init_res.authority, tenant_id=tenant.id, order_id=order_id, provider=gw.provider, amount=total_amount))
        payment_url = init_res.payment_url
    else:
        db.add(SyncEventModel(cloud_event_id=str(uuid.uuid4()), tenant_id=tenant.id, event_type="ONLINE_ORDER_CREATED", payload_json=_order_dict(order)))

    await db.commit()
    return {"order": _order_dict(order), "payment_url": payment_url}


@app.get("/api/v1/public/payments/callback/{provider}")
async def payment_callback(provider: str, Authority: str, Status: str = "OK", db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    tx = (await db.execute(select(PaymentTxModel).where(PaymentTxModel.authority == Authority))).scalar_one_or_none()
    if not tx:
        raise HTTPException(status_code=404, detail="تراکنش پرداخت یافت نشد.")
    order = (await db.execute(select(CloudOrderModel).where(CloudOrderModel.id == tx.order_id))).scalar_one()

    if Status != "OK":
        tx.status = "FAILED"
        order.payment_status = "FAILED"
        await db.commit()
        return {"verified": False, "order_code": order.order_code}

    verify = await gateways[provider.upper()].verify(tx.amount, Authority)
    if not verify.verified:
        tx.status = "FAILED"
        order.payment_status = "FAILED"
        await db.commit()
        return {"verified": False, "error": verify.error}

    tx.status = "VERIFIED"
    tx.ref_id = verify.ref_id
    order.payment_status = "PAID"
    order.status = "PENDING_ACCEPTANCE"
    db.add(SyncEventModel(cloud_event_id=str(uuid.uuid4()), tenant_id=tx.tenant_id, event_type="ONLINE_ORDER_CREATED", payload_json=_order_dict(order)))
    await db.commit()
    return {"verified": True, "ref_id": verify.ref_id, "order_code": order.order_code, "status": order.status}


@app.get("/api/v1/public/{slug}/orders/{order_code}")
async def track_online_order(slug: str, order_code: str, db: AsyncSession = Depends(get_db)) -> dict[str, Any]:
    tenant = (await db.execute(select(TenantModel).where(TenantModel.slug == slug.lower()))).scalar_one_or_none()
    if not tenant:
        raise HTTPException(status_code=404, detail="رستوران یافت نشد.")
    order = (await db.execute(
        select(CloudOrderModel).where(CloudOrderModel.tenant_id == tenant.id, CloudOrderModel.order_code == order_code)
    )).scalar_one_or_none()
    if not order:
        raise HTTPException(status_code=404, detail="سفارش یافت نشد.")
    return _order_dict(order)


def _order_dict(o: CloudOrderModel) -> dict[str, Any]:
    return {
        "id": o.id, "tenant_id": o.tenant_id, "order_code": o.order_code,
        "customer_phone": o.customer_phone, "customer_name": o.customer_name,
        "order_type": o.order_type, "table_number": o.table_number,
        "subtotal": o.subtotal, "tax_amount": o.tax_amount, "total_amount": o.total_amount,
        "payment_method": o.payment_method, "payment_status": o.payment_status,
        "status": o.status, "items": o.items_json,
    }
