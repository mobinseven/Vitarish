# SignalR delivery probe

Run from this directory with the .NET 10 Native AOT prerequisites, Node 22.15+
and a disposable Redis instance listening on loopback. Use a dedicated test
instance. The probe does not accept credentials or connect to a remote host.

```powershell
$redis = docker run --rm -d -p 127.0.0.1::6379 redis:7.4-alpine
if ($LASTEXITCODE) { throw "Redis startup failed" }
try {
    $port = (docker port $redis 6379/tcp).Split(':')[-1]
    $rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
    dotnet publish -c Release -r $rid
    if ($LASTEXITCODE) { throw "Native publish failed" }
    $binary = "bin/Release/net10.0/$rid/publish/LiveDeliveryProbe"
    if ($IsWindows) { $binary += ".exe" }
    node verify.mjs $binary $port
    if ($LASTEXITCODE) { throw "Delivery failed" }
} finally {
    docker stop $redis
}
```

The runner starts two loopback hosts under a unique Redis channel prefix.
Both WebSockets attach to one host. The other targets each connection in
sequence. The first notice on each socket must match the run and its expected
sequence. A broadcast to both clients on the first send fails this check.
A closed Redis port must produce a nonzero exit.

This synthetic fixture allows anonymous loopback connections and has no
application data. It tests direct WebSocket routing and JSON serialization.
It cannot establish Darman authorization, proxy negotiation, session revocation,
outbox delivery, or compatibility of the complete Main host. Inspect publish
warnings separately before adopting the transport.
