// Runs only on the fresh Windows runner. The client and signing material live in RUNNER_TEMP.
const assert = require("node:assert/strict");
const crypto = require("node:crypto");
const fs = require("node:fs");
const path = require("node:path");
const { setTimeout: delay } = require("node:timers/promises");

assert.equal(process.env.RUNNER_ENVIRONMENT, "github-hosted");
assert.equal(process.platform, "win32");
const work = process.env.RUNNER_TEMP;
const qz = require(path.join(work, "package", "qz-tray.js"));
const name = "Receipt test";
const output = process.argv[2];
const cert = fs.readFileSync(path.join(work, "test.crt"), "utf8");
const key = fs.readFileSync(path.join(work, "test.key"));
qz.api.setWebSocketType(WebSocket);
qz.security.setCertificatePromise((resolve) => resolve(cert));
qz.security.setSignatureAlgorithm("SHA512");
qz.security.setSignaturePromise((digest) => (resolve) => {
  resolve(crypto.sign("RSA-SHA512", Buffer.from(digest), key).toString("base64"));
});

async function ticket(index) {
  await qz.websocket.connect({ host: "127.0.0.1", usingSecure: false, keepAlive: 0, retries: 5, delay: 1 });
  try {
    assert.ok((await qz.printers.find()).includes(name));
    const data = Buffer.concat([Buffer.from([27, 64]), Buffer.from("Ticket " + index + "\n\n\n"), Buffer.from([29, 86, 0])]);
    await qz.print(qz.configs.create(name), [{ type: "raw", format: "command", flavor: "base64", data: data.toString("base64") }]);
    for (let attempt = 0; attempt < 60 && !fs.existsSync(output); attempt++) await delay(250);
    await delay(400);
    assert.deepEqual(fs.readFileSync(output), data);
    fs.unlinkSync(output);
    console.log("Verified signed job " + index + " through the Windows spooler, " + data.length + " bytes");
  } finally {
    await qz.websocket.disconnect();
  }
}

const limit = setTimeout(() => { console.error("Timeout waiting for QZ or Windows"); process.exit(1); }, 60000);
ticket(1).then(() => ticket(2)).then(() => clearTimeout(limit)).catch((error) => { console.error(error); process.exit(1); });
