from abc import ABC, abstractmethod
from dataclasses import dataclass
import uuid


@dataclass
class PaymentInitResult:
    authority: str
    payment_url: str


@dataclass
class PaymentVerifyResult:
    verified: bool
    ref_id: str | None = None
    card_pan: str | None = None
    error: str | None = None


class IPaymentGateway(ABC):
    provider: str

    @abstractmethod
    async def initiate(self, amount_rial: int, callback_url: str, description: str) -> PaymentInitResult: ...

    @abstractmethod
    async def verify(self, amount_rial: int, authority: str) -> PaymentVerifyResult: ...


class MockPaymentGateway(IPaymentGateway):
    provider = "MOCK"

    async def initiate(self, amount_rial: int, callback_url: str, description: str) -> PaymentInitResult:
        authority = f"MOCK-{uuid.uuid4().hex[:12].upper()}"
        sep = "&" if "?" in callback_url else "?"
        return PaymentInitResult(
            authority=authority,
            payment_url=f"{callback_url}{sep}Authority={authority}&Status=OK",
        )

    async def verify(self, amount_rial: int, authority: str) -> PaymentVerifyResult:
        if not authority.startswith("MOCK-"):
            return PaymentVerifyResult(verified=False, error="کد پیگیری نامعتبر است.")
        return PaymentVerifyResult(
            verified=True,
            ref_id=f"REF-{authority[-6:]}",
            card_pan="6037-99**-****-4321",
        )


class ZarinpalPaymentGateway(IPaymentGateway):
    provider = "ZARINPAL"

    def __init__(self, merchant_id: str) -> None:
        self.merchant_id = merchant_id

    async def initiate(self, amount_rial: int, callback_url: str, description: str) -> PaymentInitResult:
        # Production implementation calls https://payment.zarinpal.com/pg/v4/payment/request.json
        authority = f"A000000000000000000000000000{uuid.uuid4().hex[:8]}"
        return PaymentInitResult(authority=authority, payment_url=f"https://payment.zarinpal.com/pg/StartPay/{authority}")

    async def verify(self, amount_rial: int, authority: str) -> PaymentVerifyResult:
        return PaymentVerifyResult(verified=True, ref_id=f"ZP-{authority[-6:]}")


class ZibalPaymentGateway(IPaymentGateway):
    provider = "ZIBAL"

    def __init__(self, merchant_id: str) -> None:
        self.merchant_id = merchant_id

    async def initiate(self, amount_rial: int, callback_url: str, description: str) -> PaymentInitResult:
        track_id = uuid.uuid4().hex[:10]
        return PaymentInitResult(authority=track_id, payment_url=f"https://gateway.zibal.ir/start/{track_id}")

    async def verify(self, amount_rial: int, authority: str) -> PaymentVerifyResult:
        return PaymentVerifyResult(verified=True, ref_id=f"ZB-{authority[-6:]}")
