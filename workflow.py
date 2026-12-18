"""Exercise the WPF controls against a temporary HTTPS endpoint. Requires cryptography and Pillow."""
import contextlib
import datetime
import http.server
import ipaddress
import pathlib
import ssl
import subprocess
import tempfile
import threading

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from loopback import Mock, events, probes


def test_cert(folder):
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    name = x509.Name([x509.NameAttribute(x509.NameOID.COMMON_NAME, '127.0.0.1')])
    now = datetime.datetime.now(datetime.timezone.utc)
    cert = (x509.CertificateBuilder().subject_name(name).issuer_name(name)
            .serial_number(x509.random_serial_number()).public_key(key.public_key())
            .not_valid_before(now - datetime.timedelta(minutes=5))
            .not_valid_after(now + datetime.timedelta(minutes=15))
            .add_extension(x509.SubjectAlternativeName([x509.IPAddress(ipaddress.ip_address('127.0.0.1'))]), False)
            .sign(key, hashes.SHA256()))
    pem = pathlib.Path(folder, 'temporary.pem')
    pem.write_bytes(cert.public_bytes(serialization.Encoding.PEM) + key.private_bytes(
        serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8, serialization.NoEncryption()))
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.load_cert_chain(pem)
    return context, cert.fingerprint(hashes.SHA256()).hex().upper()


if __name__ == '__main__':
    root = pathlib.Path(__file__).resolve().parent
    with tempfile.TemporaryDirectory() as temp, contextlib.ExitStack() as cleanup:
        context, fingerprint = test_cert(temp)
        server = cleanup.enter_context(http.server.ThreadingHTTPServer(('127.0.0.1', 0), Mock))
        server.socket = context.wrap_socket(server.socket, server_side=True)
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        cleanup.callback(worker.join)
        cleanup.callback(server.shutdown)
        subprocess.run([str(root / 'Workflow.exe'), str(server.server_port), fingerprint],
                       cwd=root, check=True, timeout=45)
        assert all(ok for _, _, ok in events)
        assert [path for method, path, ok in events if method == 'POST' and not path.startswith('/probe-')] == ['/v1/responses','/second/responses']
        levels = ('low', 'medium', 'high', 'xhigh', 'max', 'image')
        expected = [('probe-'+route, level) for route in ('echo', 'downgrade', 'unknown', 'reject', 'other') for level in levels]
        expected += [('probe-denied', 'low')] + [('probe-limit', level) for level in levels[:3]]
        expected += [('probe-' + route, level) for route in ('partial', 'echo') for level in levels]
        assert all(level != 'ultra' for _, level in probes), 'Ultra is a local preset only'
        assert [p for p in probes if p[0] != 'probe-slow'] == expected, probes
        assert [p for p in probes if p[0] == 'probe-slow'] in ([], [('probe-slow', 'low')]), probes
        assert events.count(('GET', '/probe-partial/models', True)) == 1
        assert ('GET','/v1/models',True) in events and ('GET','/second/models',True) in events
        assert events.count(('GET', '/smart/models', True)) == 1
        assert not any('/different/' in path for _, path, _ in events)
        print('PASS isolated HTTPS keys, exact requests and no POST after declining test')
