import os
os.environ["DATABASE_URL"] = "sqlite+aiosqlite:///./test_aria_cloud.db"
if os.path.exists("./test_aria_cloud.db"):
    os.remove("./test_aria_cloud.db")

from fastapi.testclient import TestClient
from app.main import app, issuer


def test_full_cloud_multi_tenant_licensing_sync_and_payment_gateway():
    with TestClient(app) as client:
        # 1. Create two tenants and verify isolation
        t1 = client.post("/api/v1/vendor/tenants", json={"slug": "aria-tehran", "name": "رستوران آریا تهران"}).json()
        client.post("/api/v1/vendor/tenants", json={"slug": "cafe-shiraz", "name": "کافه شیراز", "online_ordering_enabled": False}).json()

        # 2. Issue online license key & activate it -> verify Ed25519 signature
        lic = client.post("/api/v1/vendor/licenses", json={
            "customer_name": "رستوران آریا تهران",
            "modules": ["Inventory", "CloudSync"],
            "max_waiter_devices": 5,
        }).json()
        act = client.post("/api/v1/licensing/activate", json={
            "license_key": lic["license_key"],
            "hw_hashes": ["h1", "h2", "h3"],
        }).json()
        verified_payload = issuer.verify_blob(act["signed_blob"])
        assert "Inventory" in verified_payload["modules"]
        assert verified_payload["hw_hashes"] == ["h1", "h2", "h3"]

        # 3. Desktop pushes menu item idempotently to Tenant 1 (persisted in SQLAlchemy DB!)
        headers = {"Authorization": f"Bearer {t1['sync_api_key']}"}
        push_body = {
            "events": [{
                "outbox_id": 101,
                "event_type": "MENU_ITEM_UPSERTED",
                "aggregate_id": "1",
                "payload_json": {"local_id": 1, "name": "چلوکباب کوبیده", "price": 2500000, "is_available": True},
            }]
        }
        p1 = client.post("/api/v1/sync/push", json=push_body, headers=headers).json()
        assert p1["acks"][0]["status"] == "APPLIED"
        p2 = client.post("/api/v1/sync/push", json=push_body, headers=headers).json()
        assert p2["acks"][0]["status"] == "IGNORED"

        menu2 = client.get("/api/v1/public/cafe-shiraz/menu").json()
        assert menu2["items"] == []
        assert menu2["online_ordering_enabled"] is False

        # 4. Customer OTP + Online Order with ONLINE_GATEWAY
        otp = client.post("/api/v1/public/auth/request-otp", json={"phone": "09120001122"}).json()
        v = client.post("/api/v1/public/auth/verify-otp", json={"phone": "09120001122", "code": otp["debug_otp"]}).json()
        assert v["verified"] is True

        order_resp = client.post("/api/v1/public/aria-tehran/orders", json={
            "customer_phone": "09120001122",
            "customer_name": "محسن کریمی",
            "order_type": "TAKEAWAY",
            "payment_method": "ONLINE_GATEWAY",
            "gateway_provider": "MOCK",
            "items": [{"local_id": 1, "quantity": 2}],
        }).json()
        assert order_resp["order"]["status"] == "PENDING_PAYMENT"
        assert order_resp["order"]["total_amount"] == 5500000

        pull_before = client.get("/api/v1/sync/pull?after_seq=0", headers=headers).json()
        assert len(pull_before["events"]) == 0

        cb = client.get(order_resp["payment_url"]).json()
        assert cb["verified"] is True
        assert cb["status"] == "PENDING_ACCEPTANCE"

        pull_after = client.get("/api/v1/sync/pull?after_seq=0", headers=headers).json()
        assert len(pull_after["events"]) == 1
        assert pull_after["events"][0]["event_type"] == "ONLINE_ORDER_CREATED"

        # 5. Live order tracker endpoint returns persisted order
        tracked = client.get(f"/api/v1/public/aria-tehran/orders/{order_resp['order']['order_code']}").json()
        assert tracked["payment_status"] == "PAID"
