import os
from datetime import datetime, timezone
from sqlalchemy import BigInteger, Boolean, DateTime, Float, Integer, JSON, String, Text, UniqueConstraint
from sqlalchemy.ext.asyncio import AsyncSession, async_sessionmaker, create_async_engine
from sqlalchemy.orm import DeclarativeBase, Mapped, mapped_column

DATABASE_URL = os.getenv("DATABASE_URL", "sqlite+aiosqlite:///./aria_cloud.db")

engine = create_async_engine(DATABASE_URL, future=True)
SessionLocal = async_sessionmaker(engine, expire_on_commit=False, class_=AsyncSession)


class Base(DeclarativeBase):
    pass


class TenantModel(Base):
    __tablename__ = "tenants"
    id: Mapped[str] = mapped_column(String(36), primary_key=True)
    slug: Mapped[str] = mapped_column(String(80), unique=True, index=True)
    name: Mapped[str] = mapped_column(String(160))
    phone: Mapped[str] = mapped_column(String(30), default="")
    address: Mapped[str] = mapped_column(Text, default="")
    online_ordering_enabled: Mapped[bool] = mapped_column(Boolean, default=True)
    tax_rate: Mapped[float] = mapped_column(Float, default=10.0)
    sync_api_key: Mapped[str] = mapped_column(String(120), unique=True, index=True)
    last_sync_at: Mapped[datetime | None] = mapped_column(DateTime(timezone=True), nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=lambda: datetime.now(timezone.utc))


class LicenseModel(Base):
    __tablename__ = "licenses"
    license_key: Mapped[str] = mapped_column(String(60), primary_key=True)
    license_id: Mapped[str] = mapped_column(String(36), unique=True)
    customer_name: Mapped[str] = mapped_column(String(160))
    edition: Mapped[str] = mapped_column(String(40), default="COMMERCIAL")
    modules_json: Mapped[list] = mapped_column(JSON, default=list)
    hw_hashes_json: Mapped[list | None] = mapped_column(JSON, nullable=True)
    max_waiter_devices: Mapped[int] = mapped_column(Integer, default=5)
    issued_at: Mapped[str] = mapped_column(String(50))
    expires_at: Mapped[str | None] = mapped_column(String(50), nullable=True)
    signed_blob: Mapped[str | None] = mapped_column(Text, nullable=True)
    status: Mapped[str] = mapped_column(String(20), default="ACTIVE")


class CatalogItemModel(Base):
    __tablename__ = "cloud_menu_items"
    __table_args__ = (UniqueConstraint("tenant_id", "local_id", name="uq_tenant_local_item"),)
    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    tenant_id: Mapped[str] = mapped_column(String(36), index=True)
    local_id: Mapped[int] = mapped_column(BigInteger)
    name: Mapped[str] = mapped_column(String(160))
    price: Mapped[int] = mapped_column(BigInteger)
    is_available: Mapped[bool] = mapped_column(Boolean, default=True)
    extra_json: Mapped[dict] = mapped_column(JSON, default=dict)


class AppliedOutboxModel(Base):
    __tablename__ = "applied_outbox"
    __table_args__ = (UniqueConstraint("tenant_id", "outbox_id", name="uq_tenant_outbox"),)
    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    tenant_id: Mapped[str] = mapped_column(String(36), index=True)
    outbox_id: Mapped[int] = mapped_column(BigInteger)


class CloudOrderModel(Base):
    __tablename__ = "cloud_orders"
    id: Mapped[str] = mapped_column(String(36), primary_key=True)
    tenant_id: Mapped[str] = mapped_column(String(36), index=True)
    order_code: Mapped[str] = mapped_column(String(30), index=True)
    customer_phone: Mapped[str] = mapped_column(String(20))
    customer_name: Mapped[str] = mapped_column(String(120))
    order_type: Mapped[str] = mapped_column(String(30))
    table_number: Mapped[str | None] = mapped_column(String(20), nullable=True)
    delivery_address: Mapped[str | None] = mapped_column(Text, nullable=True)
    subtotal: Mapped[int] = mapped_column(BigInteger)
    tax_amount: Mapped[int] = mapped_column(BigInteger)
    total_amount: Mapped[int] = mapped_column(BigInteger)
    payment_method: Mapped[str] = mapped_column(String(30))
    payment_status: Mapped[str] = mapped_column(String(30))
    status: Mapped[str] = mapped_column(String(30))
    items_json: Mapped[list] = mapped_column(JSON, default=list)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=lambda: datetime.now(timezone.utc))


class PaymentTxModel(Base):
    __tablename__ = "cloud_payment_transactions"
    authority: Mapped[str] = mapped_column(String(100), primary_key=True)
    tenant_id: Mapped[str] = mapped_column(String(36), index=True)
    order_id: Mapped[str] = mapped_column(String(36), index=True)
    provider: Mapped[str] = mapped_column(String(30))
    amount: Mapped[int] = mapped_column(BigInteger)
    status: Mapped[str] = mapped_column(String(30), default="INITIATED")
    ref_id: Mapped[str | None] = mapped_column(String(80), nullable=True)


class SyncEventModel(Base):
    __tablename__ = "sync_events"
    sequence_id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    cloud_event_id: Mapped[str] = mapped_column(String(36), unique=True)
    tenant_id: Mapped[str] = mapped_column(String(36), index=True)
    event_type: Mapped[str] = mapped_column(String(60))
    payload_json: Mapped[dict] = mapped_column(JSON, default=dict)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=lambda: datetime.now(timezone.utc))


async def init_db() -> None:
    async with engine.begin() as conn:
        await conn.run_sync(Base.metadata.create_all)
