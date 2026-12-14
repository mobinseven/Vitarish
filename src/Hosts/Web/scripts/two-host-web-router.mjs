import http from "node:http";

/** Test ingress: preserve the browser's origin while serving each actual Web app. */
export function createTwoHostWebRouter({ landingHost, landingTarget, ownerTarget }) {
  const forward = (request, onResponse) => {
    const target = new URL(request.headers.host === landingHost ? landingTarget : ownerTarget);
    return http.request({
      hostname: target.hostname,
      port: target.port,
      method: request.method,
      path: request.url,
      headers: request.headers,
    }, onResponse);
  };
  const server = http.createServer((request, response) => {
    const upstream = forward(request, incoming => {
      response.writeHead(incoming.statusCode ?? 502, incoming.headers);
      incoming.on("error", () => response.destroy());
      incoming.pipe(response);
    });
    upstream.on("error", () => {
      if (response.headersSent) response.destroy();
      else { response.writeHead(502); response.end(); }
    });
    request.on("aborted", () => upstream.destroy());
    response.on("close", () => { if (!response.writableEnded) upstream.destroy(); });
    request.pipe(upstream);
  });
  server.on("upgrade", (request, browser, head) => {
    const upstream = forward(request, incoming => {
      incoming.resume();
      browser.end(`HTTP/1.1 ${incoming.statusCode} ${incoming.statusMessage}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n`);
    });
    upstream.on("upgrade", (response, target, buffered) => {
      browser.on("error", () => target.destroy());
      browser.on("close", () => target.destroy());
      target.on("error", () => browser.destroy());
      target.on("close", () => browser.destroy());
      const headers = [];
      for (let index = 0; index < response.rawHeaders.length; index += 2)
        headers.push(`${response.rawHeaders[index]}: ${response.rawHeaders[index + 1]}`);
      browser.write(`HTTP/1.1 ${response.statusCode} ${response.statusMessage}\r\n${headers.join("\r\n")}\r\n\r\n`);
      if (buffered.length) browser.write(buffered);
      if (head.length) target.write(head);
      browser.pipe(target).pipe(browser);
    });
    browser.on("error", () => upstream.destroy());
    upstream.on("error", () => browser.destroy());
    upstream.end();
  });
  return server;
}
