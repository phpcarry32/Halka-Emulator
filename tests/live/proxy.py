"""A pretend internet for the proxy test: a proxy with a login (8100), a web site (8101) and a STUN server (UDP 3478).
Every event is one line in the log given as the only argument."""
import base64, http.server, json, socket, socketserver, struct, sys, threading

log = open(sys.argv[1], "w", buffering=1)
PAGE = b"""<!doctype html><title>rtc</title><script>
const p = new RTCPeerConnection({iceServers: [{urls: 'stun:10.0.2.2:3478'}]}), seen = [];
p.createDataChannel('x');
p.onicecandidate = e => { if (e.candidate) seen.push(e.candidate.type + '/' + e.candidate.protocol); };
p.createOffer().then(o => p.setLocalDescription(o));
setTimeout(() => fetch('/result?zone=' + Intl.DateTimeFormat().resolvedOptions().timeZone + '&seen=' + seen.join(',')), 8000);
</script>"""


class Site(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        log.write(f"SITE {self.path}\n")
        body = json.dumps({"ip": "203.0.113.7", "city": "Tokyo", "country": "Japan", "timezone": {"id": "Asia/Tokyo"}}).encode() if self.path == "/ip" else PAGE
        self.send_response(200)
        self.send_header("Content-Type", "application/json" if self.path == "/ip" else "text/html")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *a):
        pass


class Proxy(socketserver.StreamRequestHandler):
    def handle(self):
        first = self.rfile.readline().decode("latin1").split()
        head = []
        while (line := self.rfile.readline()) not in (b"\r\n", b""):
            head.append(line)
        if len(first) != 3:
            return
        want = b"Basic " + base64.b64encode(b"me:secret")
        if not any(h.lower().startswith(b"proxy-authorization:") and want in h for h in head):
            log.write("PROXY refused\n")
            self.wfile.write(b"HTTP/1.1 407 Login\r\nContent-Length: 0\r\n\r\n")
            return
        log.write(f"PROXY {first[0]} {first[1]}\n")
        target = first[1] if first[0] == "CONNECT" else first[1].split("/")[2]
        host, _, port = target.partition(":")
        try:
            far = socket.create_connection(("127.0.0.1" if host == "10.0.2.2" else host, int(port or 80)), 15)
        except OSError:
            self.wfile.write(b"HTTP/1.1 502 No\r\n\r\n")
            return
        if first[0] == "CONNECT":
            self.wfile.write(b"HTTP/1.1 200 OK\r\n\r\n")
        else:
            path = "/" + first[1].split("/", 3)[3] if first[1].count("/") > 2 else "/"
            far.sendall(f"{first[0]} {path} HTTP/1.1\r\n".encode() + b"".join(head) + b"\r\n")

        def pump(read, write, end):
            try:
                while data := read(65536):
                    write(data)
            except OSError:
                pass
            try:
                end.shutdown(socket.SHUT_WR)
            except OSError:
                pass

        t = threading.Thread(target=pump, args=(self.rfile.read1, far.sendall, far), daemon=True)
        t.start()
        pump(far.recv, self.wfile.write, self.connection)
        far.close()


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = daemon_threads = True


threading.Thread(target=Server(("127.0.0.1", 8101), Site).serve_forever, daemon=True).start()
threading.Thread(target=Server(("127.0.0.1", 8100), Proxy).serve_forever, daemon=True).start()
udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
udp.bind(("127.0.0.1", 3478))
while True:
    data, who = udp.recvfrom(2048)
    if len(data) < 20:
        continue
    log.write("STUN packet\n")
    ip = struct.unpack("!I", socket.inet_aton("198.51.100.9"))[0] ^ 0x2112A442
    udp.sendto(struct.pack("!HHI", 0x101, 12, 0x2112A442) + data[8:20] + struct.pack("!HHBBHI", 0x20, 8, 0, 1, who[1] ^ 0x2112, ip), who)
