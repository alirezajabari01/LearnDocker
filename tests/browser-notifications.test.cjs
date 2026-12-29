const { test } = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const vm = require("node:vm");
const source = readFileSync(require("node:path").join(__dirname, "../Frontend/browser-notifications.js"), "utf8");

function setup({ permission = "granted", supported = true } = {}) {
  const button = { disabled: false, addEventListener(_, handler) { this.click = handler; } };
  const status = { textContent: "" };
  const notices = [];
  const timers = new Map();
  let timerId = 0;
  let items = [{ id: 1, title: "Old", text: "Old body" }];
  let failure = false;
  let calls = 0;
  class Notification {
    static permission = permission;
    static async requestPermission() { return this.permission; }
    constructor(title, options) { notices.push({ title, options }); }
  }
  const context = {
    window: { isSecureContext: true, ...(supported ? { Notification } : {}) },
    Notification,
    document: { getElementById: id => id === "enable-browser-notifications" ? button : status },
    endpoints: { notifications: "http://localhost:5103/api/notifications" },
    AbortController,
    setTimeout: (callback, delay) => { timers.set(++timerId, { callback, delay }); return timerId; },
    clearTimeout: id => timers.delete(id),
    fetch: async () => {
      calls++;
      if (failure) throw new Error("offline");
      return { ok: true, json: async () => items };
    }
  };
  vm.runInNewContext(source, context);
  return {
    button, status, notices, Notification,
    setItems(value) { items = value; },
    setFailure(value) { failure = value; },
    get calls() { return calls; },
    async nextPoll() {
      const [id, timer] = [...timers].find(([, item]) => item.delay === 5000) ?? [];
      assert.ok(timer, "A five-second poll should be scheduled");
      timers.delete(id);
      await timer.callback();
    }
  };
}

test("permission is requested by click; baseline is silent; new IDs display only once", async () => {
  const app = setup();
  assert.equal(app.calls, 0);
  await app.button.click();
  assert.equal(app.notices.length, 0);
  app.setItems([{ id: 1 }, { id: 2, title: "New mission", text: "Details" }]);
  await app.nextPoll();
  assert.equal(app.notices.length, 1);
  assert.equal(app.notices[0].title, "New mission");
  assert.equal(app.notices[0].options.body, "Details");
  await app.nextPoll();
  assert.equal(app.notices.length, 1);
});

test("denied or dismissed permission does not poll", async () => {
  for (const permission of ["denied", "default"]) {
    const app = setup({ permission });
    await app.button.click();
    assert.equal(app.calls, 0);
    assert.equal(app.button.disabled, false);
  }
});

test("network failure retries without losing unseen notifications", async () => {
  const app = setup();
  await app.button.click();
  app.setFailure(true);
  await app.nextPoll();
  assert.match(app.status.textContent, /offline/);
  app.setFailure(false);
  app.setItems([{ id: 2, title: "Recovered", text: "Message" }]);
  await app.nextPoll();
  assert.equal(app.notices.length, 1);
});

test("revoked permission stops polling", async () => {
  const app = setup();
  await app.button.click();
  app.Notification.permission = "denied";
  await app.nextPoll();
  assert.equal(app.calls, 1);
  assert.equal(app.button.disabled, false);
});

test("unsupported browsers disable activation", () => {
  const app = setup({ supported: false });
  assert.equal(app.button.disabled, true);
  assert.equal(app.calls, 0);
});
