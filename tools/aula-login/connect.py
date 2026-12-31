"""Log in to Aula with your own MitID and hand the login over to Alfred.

* The login runs here, on this PC, with nickknissen/aula v1.31.0 (the reviewed trial's copy).
  Every request passes a guard with an exact host list.
* Nothing is written to disk except Alfred's address. No token is printed or logged.
* The hand-over goes through your own browser, where you are signed in to Alfred: the login is
  encrypted to a key only Alfred holds, and is only ever sent to the Alfred address you gave.
"""

import asyncio
import base64
import getpass
import json
import logging
import os
import re
import sys
import threading
import webbrowser
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlencode, urlsplit

SITE = re.compile(r"https://alfred-test-[0-9a-f]{12}\.azurewebsites\.net")

# Exact host names only; no subdomain matching.
LOGIN_HOSTS = (
    "login.aula.dk",
    "www.aula.dk",
    "broker.unilogin.dk",
    "login.nemlog-in.dk",
    "nemlog-in.mitid.dk",
    "www.mitid.dk",
)
# The only calls to Aula's API the login may make. All of them read.
AULA_GET = {"profiles.getProfilesByLogin", "profiles.getProfileContext"}


class Blocked(Exception):
    pass


def install_guard() -> None:
    import httpx

    original = httpx.AsyncClient._send_single_request

    async def guarded(self, request):
        url = request.url
        reason = None
        if url.scheme != "https":
            reason = f"not https: {url.host}"
        elif url.host not in LOGIN_HOSTS:
            reason = f"unexpected host: {url.host}"
        elif url.host in ("www.aula.dk", "login.aula.dk") and url.path.startswith("/api/"):
            method = url.params.get("method", "")
            if request.method != "GET" or method not in AULA_GET:
                reason = f"Aula call not on the list: {request.method} {method}"
        if reason:
            print(f"\nSTOPPET af spærringen - {reason}", file=sys.stderr)
            raise Blocked(reason)
        return await original(self, request)

    httpx.AsyncClient._send_single_request = guarded


# ---------------------------------------------------------------- login


async def login() -> dict | None:
    from aula import authenticate
    from aula.utils.html import strip_control_chars
    from aula.utils.qr import TerminalQRDisplay

    install_guard()
    username = input("MitID bruger-id: ").strip()
    if not username:
        return None
    method = input("Tryk Enter for MitID-appen, eller skriv k for kodeviser: ")

    async def choose(identities: list[str]) -> int:
        print("\nMitID har flere identiteter. Vælg den private (forælder):")
        for number, identity in enumerate(identities, 1):
            print(f"  {number}. {strip_control_chars(identity)}")
        while True:
            answer = input("Nummer: ").strip()
            if answer.isdigit() and 1 <= int(answer) <= len(identities):
                return int(answer) - 1

    async def digits() -> str:
        return input("6 cifre fra kodeviseren: ")

    async def password() -> str:
        return getpass.getpass("MitID-adgangskode (vises ikke, gemmes ikke): ")

    def otp(code: str) -> None:
        print(f"\nSKRIV DENNE KODE I MITID-APPEN: {code}\n")

    qr = TerminalQRDisplay()
    try:
        # No token storage: the login stays in memory.
        return await authenticate(
            username,
            on_qr_codes=qr.show,
            on_qr_done=qr.done,
            on_otp_code=otp,
            on_identity_selected=choose,
            auth_method="token" if method.strip().lower() == "k" else "app",
            on_token_digits=digits,
            on_password=password,
            force_login=True,
        )
    finally:
        qr.stop()


# ---------------------------------------------------------------- hand-over


def _text(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def _bytes(text: str) -> bytes:
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


def seal(public_key: str, session: dict) -> dict:
    """Encrypt the login so only the Alfred that made the key can read it."""
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import padding
    from cryptography.hazmat.primitives.ciphers.aead import AESGCM

    tokens = session.get("tokens") or {}
    payload = {
        "refresh_token": tokens["refresh_token"],
        "access_token": tokens["access_token"],
        "expires_at": tokens.get("expires_at"),
        "cookies": session.get("cookies") or {},
    }
    key, iv = AESGCM.generate_key(256), os.urandom(12)
    oaep = padding.OAEP(mgf=padding.MGF1(hashes.SHA256()), algorithm=hashes.SHA256(), label=None)
    return {
        "key": _text(serialization.load_der_public_key(_bytes(public_key)).encrypt(key, oaep)),
        "iv": _text(iv),
        "data": _text(AESGCM(key).encrypt(iv, json.dumps(payload).encode(), None)),
    }


def server(site: str, session: dict) -> HTTPServer:
    """A page on this PC only, which sends the browser back to Alfred with the sealed login."""

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *arguments):
            pass

        def do_GET(self):
            url = urlsplit(self.path)
            query = parse_qs(url.query)
            expected = f"127.0.0.1:{self.server.server_port}"
            if url.path != "/" or self.headers.get("Host") != expected or "key" not in query or "ticket" not in query:
                self.send_error(404)
                return
            try:
                sealed = seal(query["key"][0], session)
            except Exception:
                self.send_error(400)
                return
            sealed["ticket"] = query["ticket"][0]
            self.send_response(302)
            self.send_header("Location", f"{site}/aula/tilslut#{urlencode(sealed)}")
            self.send_header("Cache-Control", "no-store")
            self.send_header("Referrer-Policy", "no-referrer")
            self.end_headers()

    return HTTPServer(("127.0.0.1", 0), Handler)


def alfred_address() -> str | None:
    saved = Path(os.environ["LOCALAPPDATA"]) / "Alfred" / "Aula" / "site.txt"
    if saved.exists():
        site = saved.read_text(encoding="utf-8").strip()
        if SITE.fullmatch(site):
            return site
    print("Åbn Alfred (Azure Test) i browseren og kopiér adressen fra adresselinjen.")
    typed = input("Alfreds adresse: ").strip()
    found = SITE.match(typed)
    if not found:
        print("Det er ikke adressen på Alfred Test (https://alfred-test-….azurewebsites.net).")
        return None
    saved.parent.mkdir(parents=True, exist_ok=True)
    saved.write_text(found.group(0), encoding="utf-8")
    return found.group(0)


def main() -> None:
    os.system("")  # turn on ANSI handling in the Windows console, for the QR animation
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(errors="replace")
    logging.basicConfig(level=logging.CRITICAL)
    try:
        site = alfred_address()
        if not site:
            return
        print("\nLog ind i Aula med dit eget MitID. Der hentes ingenting i dette trin.\n")
        session = asyncio.run(login(), loop_factory=asyncio.SelectorEventLoop)
        if not session:
            return
        with server(site, session) as local:
            threading.Thread(target=local.serve_forever, daemon=True).start()
            address = f"{site}/aula/tilslut?port={local.server_port}"
            print("\nDu er logget ind. Nu åbner browseren Alfred.")
            print("Tryk 'Gem Aula-forbindelsen' i browseren.")
            print(f"Åbner den ikke, så indsæt denne adresse selv:\n{address}\n")
            webbrowser.open(address)
            input("Tryk Enter her, når Alfred viser 'Aula er tilsluttet' ...")
            local.shutdown()
        print("Færdig. Loginet er ikke gemt på denne pc.")
    except KeyboardInterrupt:
        print("\nStoppet.")
    except Exception as error:
        # The type only: messages can carry names or addresses.
        print(f"\nStoppet på en fejl: {type(error).__name__} {getattr(error, 'status_code', '')}")


if __name__ == "__main__":
    main()
