import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createInterface } from "node:readline";
import { randomUUID } from "node:crypto";

const [, , executable, port] = process.argv;
assert.ok(executable && port, "Usage: node verify.mjs <executable> <loopback Redis port>");
const eventId = randomUUID();
const children = [];
const sockets = [];
const deadline = AbortSignal.timeout(25000);
const separator = "\x1e";

async function start() {
  const child = spawn(executable, [port, eventId], { stdio: ["pipe", "pipe", "inherit"] });
  children.push(child);
  const lines = createInterface({ input: child.stdout });
  const exit = once(child, "exit");
  const url = await Promise.race([
    once(lines, "line").then(([line]) => new URL(line)),
    exit.then(() => assert.fail("Probe exited before listening")),
  ]);
  assert.equal(url.hostname, "127.0.0.1");
  url.protocol = "ws:";
  return { child, url, exit };
}

async function connect(url) {
  const socket = new WebSocket(url);
  sockets.push(socket);
  const ready = Promise.withResolvers();
  const received = Promise.withResolvers();
  let handshake = false;
  socket.onopen = () => socket.send('{"protocol":"json","version":1}' + separator);
  socket.onerror = () => ready.reject(new Error("WebSocket failed"));
  socket.onclose = () => ready.reject(new Error("Connection closed before ready"));
  socket.onmessage = ({ data }) => {
    const frames = data.split(separator);
    assert.equal(frames.pop(), "");
    for (const frame of frames) {
      const message = JSON.parse(frame);
      if (!handshake) {
        assert.deepEqual(message, {});
        handshake = true;
      } else if (message.type !== 6) {
        assert.equal(message.type, 1);
        assert.equal(message.arguments.length, 1);
        const [payload] = message.arguments;
        if (message.target === "Ready") {
          assert.match(payload.connectionId, /^[\w-]+$/);
          ready.resolve(payload.connectionId);
        } else {
          assert.equal(message.target, "Notice");
          received.resolve(payload);
        }
      }
    }
  };
  return { id: await ready.promise, notice: received.promise };
}

async function verify() {
  const [receiver, sender] = await Promise.all([start(), start()]);
  const first = await connect(receiver.url);
  const second = await connect(receiver.url);
  assert.notEqual(first.id, second.id);
  sender.child.stdin.write(first.id + "\n");
  assert.deepEqual(await first.notice, { eventId, sequence: 1 });
  // A broadcast would already have resolved the second client's first notice.
  sender.child.stdin.write(second.id + "\n");
  assert.deepEqual(await second.notice, { eventId, sequence: 2 });
  for (const socket of sockets) socket.close();
  for (const child of children) child.stdin.end();
  for (const server of [sender, receiver]) assert.deepEqual(await server.exit, [0, null]);
  console.log("Two-process targeted SignalR delivery passed.");
}

try {
  await Promise.race([verify(), once(deadline, "abort").then(() => assert.fail("Probe timed out"))]);
} finally {
  for (const socket of sockets) socket.close();
  for (const child of children) if (child.exitCode === null) child.kill();
}
