import base64
import json
from typing import Any
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
from cryptography.hazmat.primitives import serialization

PREFIX = "ARIA1."


def b64url_encode(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def b64url_decode(data: str) -> bytes:
    pad = "=" * ((4 - len(data) % 4) % 4)
    return base64.urlsafe_b64decode(data + pad)


class Ed25519LicenseIssuer:
    def __init__(self, private_key_bytes: bytes | None = None) -> None:
        if private_key_bytes:
            self._priv = Ed25519PrivateKey.from_private_bytes(private_key_bytes)
        else:
            self._priv = Ed25519PrivateKey.generate()
        self._pub = self._priv.public_key()

    @property
    def public_key_base64(self) -> str:
        raw = self._pub.public_bytes(
            encoding=serialization.Encoding.Raw,
            format=serialization.PublicFormat.Raw,
        )
        return base64.b64encode(raw).decode("ascii")

    def sign_payload(self, payload: dict[str, Any]) -> str:
        payload_bytes = json.dumps(payload, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
        signature = self._priv.sign(payload_bytes)
        return f"{PREFIX}{b64url_encode(payload_bytes)}.{b64url_encode(signature)}"

    def verify_blob(self, blob: str) -> dict[str, Any]:
        if not blob.startswith(PREFIX):
            raise ValueError("Invalid license prefix")
        parts = blob[len(PREFIX):].split(".")
        if len(parts) != 2:
            raise ValueError("Invalid license structure")
        payload_bytes = b64url_decode(parts[0])
        sig_bytes = b64url_decode(parts[1])
        self._pub.verify(sig_bytes, payload_bytes)
        return json.loads(payload_bytes.decode("utf-8"))
