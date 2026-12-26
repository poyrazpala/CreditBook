// Drives the phone page (as served by the phone server) against a fake DOM and a scripted fetch.
// Usage: node PhonePageTest.js <folder with index.html and app.js>
"use strict";
const fs = require("fs"), vm = require("vm"), path = require("path");
const folder = process.argv[2];
const html = fs.readFileSync(path.join(folder, "index.html"), "utf8");
const script = fs.readFileSync(path.join(folder, "app.js"), "utf8");
const tick = () => new Promise(r => setImmediate(() => setImmediate(r)));

class Node {
  constructor(tag) { Object.assign(this, { tag, children: [], dataset: {}, listeners: {}, hidden: false, disabled: false, value: "", _text: "", open: false, elements: {}, queries: {}, classList: { toggle() {} } }); }
  set textContent(t) { this._text = String(t); this.children = []; }
  get textContent() { return [this._text, ...this.children.map(c => c.textContent)].filter(Boolean).join(" "); }
  append(...n) { this.children.push(...n); }
  replaceChildren(...n) { this._text = ""; this.children = n; }
  addEventListener(e, f) { (this.listeners[e] ||= []).push(f); }
  async fire(e) { for (const f of this.listeners[e] || []) f({ preventDefault() {} }); await tick(); }
  querySelector(s) { return this.queries[s] ||= new Node(s); }
  showModal() { this.open = true; }
  close() { this.open = false; }
  reset() { for (const f of Object.values(this.elements)) f.value = ""; }
  all() { return [this, ...this.children.flatMap(c => c.all())]; }
}

function page() {
  const ids = {};
  for (const [tag, id] of html.matchAll(/<[a-z0-9]+ [^>]*\bid="([^"]+)"[^>]*>/g)) {
    ids[id] = new Node(id);
    if (tag.includes("data-write")) ids[id].dataset.write = "1";
    if (/\shidden[\s>]/.test(tag)) ids[id].hidden = true;
  }
  ids.fields.children = ["name", "phone", "amount", "description", "date", "dueDate", "reason"].map(name => {
    const label = new Node("label");
    label.dataset.field = name;
    ids["sheet-form"].elements[name] = new Node(name);
    return label;
  });
  const account = (id, name, phone) => ({ ledger: "L1", customer: { id, name, phone, balance: 250, note: null }, familyBalance: 250,
    debts: [{ id: 3, amount: 300, outstanding: 250, description: null, date: "2026-12-01", dueDate: "2026-12-10", isVoided: false, canVoid: true, isOverdue: true }],
    payments: [{ id: 1, amount: 50, date: "2026-12-02", isReversed: false, allocations: [] }],
    relatives: [{ id: 2, name: "Ayşe Kaya", phone: "05550000002", balance: 0 }], dueDateChanges: [] });
  // What the computer would answer; tests change it between steps.
  const server = { ledger: "L1", getFails: false, post: "ok", hold: null, posts: [] };
  const answer = (status, data) => ({ ok: status === 200, status, json: async () => data });
  async function fetch(url, options) {
    if (options.method === "POST") {
      server.posts.push({ url, headers: options.headers, body: JSON.parse(options.body) });
      if (server.post === "network") throw new Error("network");
      if (server.post === "stale") return answer(412, { error: "Kayıt kaydedilmedi: defter yenilendi." });
      return answer(200, { id: 9 });
    }
    if (server.hold) await server.hold;
    if (server.getFails) throw new Error("network");
    if (url === "/api/session") return answer(200, { name: "T", canWrite: true, today: "2026-12-26", ledger: server.ledger });
    if (url === "/api/overview") return answer(200, { ledger: server.ledger, totalReceivable: 98766772.1, totalOverdue: 0,
      customers: [{ id: 1, name: "Ahmet Yılmaz", phone: "05551234567", balance: 250, overdue: 0 }] });
    const id = Number(url.split("/").pop());
    const data = id === 2 ? account(2, "Ayşe Kaya", "05550000002") : account(id, "Ahmet Yılmaz", "05551234567");
    data.ledger = server.ledger;
    return answer(200, data);
  }
  let refresh;
  const context = {
    document: { hidden: false, addEventListener() {}, createElement: t => new Node(t),
      getElementById: id => { if (!ids[id]) throw new Error("missing #" + id); return ids[id]; },
      querySelectorAll: s => s === "[data-write]" ? Object.values(ids).flatMap(n => n.all()).filter(n => n.dataset.write) : [] },
    window: { addEventListener() {}, scrollTo() {} }, location: { hash: "", pathname: "/" }, history: { replaceState() {} },
    fetch, setTimeout, clearTimeout, setInterval: f => { refresh = f; }, AbortController, URLSearchParams, Intl,
    crypto: require("crypto").webcrypto, console
  };
  vm.runInNewContext(script, context);
  const form = ids["sheet-form"];
  return {
    ids, server,
    notice: () => ids.notice.textContent,
    refresh: async () => { refresh(); await tick(); },
    open: async () => { await tick(); await ids.customers.children[0].children[0].fire("click"); },
    pay: async amount => { await ids["take-payment"].fire("click"); form.elements.amount.value = amount; await form.fire("submit"); },
    confirm: () => form.fire("submit"),
    writeButtons: () => context.document.querySelectorAll("[data-write]"),
    rowButton: text => [...ids.debts.all(), ...ids.payments.all()].find(n => n.tag === "button" && n.textContent === text)
  };
}

function check(value, message) {
  if (!value) throw new Error(message);
}

(async () => {
  let p = page();
  await tick();
  check(p.ids.customers.textContent.includes("250,00\u00a0₺"), "amount and sign can break apart");
  check(p.ids["total-receivable"].textContent === "98.766.772,10\u00a0₺", "total is not formatted");

  // The old screen goes at once when switching accounts.
  await p.open();
  let release;
  p.server.hold = new Promise(r => release = r);
  await p.ids.relatives.children[0].children[0].fire("click");
  check(p.ids["account-screen"].hidden && p.ids["list-screen"].hidden && !p.ids["loading-screen"].hidden, "old account stays usable");
  release();
  p.server.hold = null;
  await tick();
  check(p.ids["account-name"].textContent === "Ayşe Kaya" && !p.ids["account-screen"].hidden, "relative did not open");

  // Who and which ledger are fixed when the form opens.
  p = page();
  await p.open();
  await p.ids["take-payment"].fire("click");
  p.ids["sheet-form"].elements.amount.value = "10";
  p.server.ledger = "L2";
  await p.refresh();
  await p.confirm();
  check(p.ids["summary-text"].textContent.startsWith("Ahmet Yılmaz · 05551234567 "), "wrong person in summary");
  await p.confirm();
  check(p.server.posts[0].headers["X-Ledger"] === "L1", "form took a newer ledger id");
  check(p.notice() === "Kaydedildi.", "no saved notice: " + p.notice());

  // Refused because the ledger changed: not an unknown outcome.
  p.server.post = "stale";
  await p.pay("10");
  await p.confirm();
  check(!p.ids.sheet.open && p.notice().includes("kaydedilmedi") && !p.notice().includes("belirsiz"), "412 shown wrongly: " + p.notice());
  check(p.writeButtons().every(b => !b.disabled), "412 locked the screen");

  // Settling sends what was on screen.
  p.server.post = "ok";
  await p.rowButton("Kapat").fire("click");
  await p.confirm();
  check(p.server.posts.at(-1).body.outstanding === "250", "outstanding not sent");

  // Saved, but the screen could not be refreshed.
  await p.pay("10");
  p.server.getFails = true;
  await p.confirm();
  check(p.notice().includes("Kaydedildi, ancak"), "refresh failure not told apart: " + p.notice());

  // Unknown outcome: no resend, nothing can be entered until a new load succeeds.
  p = page();
  await p.open();
  await p.pay("10");
  p.server.post = "network";
  p.server.getFails = true;
  await p.confirm();
  check(p.server.posts.length === 1 && p.notice().includes("belirsiz"), "unknown outcome not reported");
  check(p.writeButtons().length >= 6 && p.writeButtons().every(b => b.disabled), "writes stay enabled");
  await p.refresh();
  check(p.writeButtons().every(b => b.disabled), "a failed load unlocked writes");
  await p.ids["take-payment"].fire("click");
  check(!p.ids.sheet.open, "a locked form opened");
  p.server.getFails = false;
  await p.refresh();
  check(p.writeButtons().every(b => !b.disabled), "a successful load did not unlock");
  console.log("ok");
})().catch(error => { console.error(error.message); process.exit(1); });
