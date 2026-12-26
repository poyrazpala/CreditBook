"use strict";

// The server owns every account rule; this file only shows data and forwards typed text.
const $ = id => document.getElementById(id);
const money = new Intl.NumberFormat("tr-TR", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
// A non-breaking space keeps the sign next to its amount.
const lira = value => money.format(value) + "\u00a0₺";
const day = value => value.split("-").reverse().join(".");

let session = null;
let overview = null;
let account = null;
let customerId = null;
let filter = "all";
let sheet = null;
let sending = false;
let rendered = "";
let loadNumber = 0;
let latestLoad = null;
// Number of the last load started before a write with an unknown outcome; null when nothing is unsure.
let unsureSince = null;

function element(tag, text, className) {
  const node = document.createElement(tag);
  if (text !== undefined) node.textContent = text;
  if (className) node.className = className;
  return node;
}

function line(left, right, className) {
  const node = element("div", undefined, "line " + (className || ""));
  node.append(element("span", left), element("strong", right));
  return node;
}

function button(text, action, className) {
  const node = element("button", text, className);
  node.type = "button";
  node.addEventListener("click", action);
  return node;
}

async function request(path, body, key, ledger) {
  const options = { credentials: "same-origin", cache: "no-store", headers: {} };
  const abort = new AbortController();
  const timer = setTimeout(() => abort.abort(), 15000);
  options.signal = abort.signal;
  if (body !== undefined) {
    options.method = "POST";
    options.body = JSON.stringify(body);
    options.headers["Content-Type"] = "application/json";
    if (key) options.headers["Idempotency-Key"] = key;
    if (ledger) options.headers["X-Ledger"] = ledger;
  }
  try {
    const response = await fetch(path, options);
    const data = await response.json();
    $("offline").hidden = true;
    if (!response.ok) throw Object.assign(new Error(data.error || "İşlem tamamlanamadı."), { status: response.status });
    return data;
  } catch (error) {
    if (!error.status) $("offline").hidden = false;
    throw error;
  } finally {
    clearTimeout(timer);
  }
}

function newKey() {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, "0")).join("");
}

function notice(text) {
  $("notice").textContent = text || "";
  $("notice").hidden = !text;
}

function show(screen) {
  for (const id of ["pair-screen", "loading-screen", "list-screen", "account-screen"]) $(id).hidden = id !== screen;
}

// After an unknown outcome nothing can be entered until fresh data is on screen.
function lockWrites() {
  for (const node of document.querySelectorAll("[data-write]")) node.disabled = unsureSince !== null;
}

function showPairing() {
  session = null;
  account = null;
  customerId = null;
  rendered = "";
  if ($("sheet").open) $("sheet").close();
  show("pair-screen");
}

// Resolves to true when the newest data is on screen.
function load() {
  const number = ++loadNumber;
  latestLoad = runLoad(number);
  return latestLoad;
}

async function runLoad(number) {
  const id = customerId;
  try {
    const current = await request("/api/session");
    const data = await request(id === null ? "/api/overview" : "/api/customers/" + id);
    // A slower, older answer must not replace what a newer one shows.
    if (number !== loadNumber) return latestLoad;
    session = current;
    for (const node of document.querySelectorAll(".device-name"))
      node.textContent = session.name + (session.canWrite ? "" : " · yalnız görüntüleme");
    const signature = JSON.stringify([current, id, data]);
    if (id === null) {
      overview = data;
      if (signature !== rendered) renderOverview();
      show("list-screen");
    } else {
      // A restore on the computer can give this number to someone else.
      if (account && account.customer.id === id && (account.customer.name !== data.customer.name || account.customer.phone !== data.customer.phone)) {
        if ($("sheet").open) $("sheet").close();
        notice("Bu hesabın bilgileri bilgisayarda değişti. Kayıt girmeden önce adı ve telefonu kontrol edin.");
      }
      account = data;
      if (signature !== rendered) renderAccount();
      show("account-screen");
    }
    rendered = signature;
    if (unsureSince !== null && number > unsureSince) unsureSince = null;
    lockWrites();
    return true;
  } catch (error) {
    if (number !== loadNumber) return latestLoad;
    if (error.status === 401) showPairing();
    else if (error.status === 400 && id !== null) { notice(error.message); openList(); }
    else if (error.status) notice(error.message);
    return false;
  }
}

// The old screen goes at once, so nothing on it can be used for the next account.
function switchTo(id) {
  customerId = id;
  account = null;
  rendered = "";
  show("loading-screen");
  return load();
}

function openList() {
  return switchTo(null);
}

function openAccount(id) {
  notice("");
  window.scrollTo(0, 0);
  return switchTo(id);
}

function renderOverview() {
  $("total-receivable").textContent = lira(overview.totalReceivable);
  $("total-overdue").textContent = lira(overview.totalOverdue);
  $("new-customer").hidden = !session.canWrite;
  renderCustomers();
}

function renderCustomers() {
  const text = $("search").value.trim().toLocaleLowerCase("tr-TR");
  const rows = overview.customers.filter(c =>
    (filter !== "debt" || c.balance > 0) && (filter !== "overdue" || c.overdue > 0) &&
    (!text || c.name.toLocaleLowerCase("tr-TR").includes(text) || (c.phone || "").includes(text)));
  $("customers").replaceChildren(...rows.map(c => {
    const open = button(undefined, () => openAccount(c.id), "row-button");
    open.append(line(c.name, lira(c.balance)), element("div", c.phone || "", "muted"));
    if (c.overdue > 0) open.append(element("div", "Geciken " + lira(c.overdue), "warning"));
    const item = element("li", undefined, "button-row");
    item.append(open);
    return item;
  }));
  if (!rows.length) $("customers").append(element("li", "Müşteri bulunamadı.", "muted"));
}

function who() {
  return account.customer.name + " · " + (account.customer.phone || "telefon yok");
}

function renderAccount() {
  const { customer, debts, payments, relatives, dueDateChanges } = account;
  $("account-name").textContent = customer.name;
  $("account-phone").textContent = customer.phone || "";
  $("account-note").textContent = customer.note || "";
  $("account-balance").textContent = lira(customer.balance);
  $("account-family").textContent = lira(account.familyBalance);
  $("take-payment").hidden = !session.canWrite || customer.balance <= 0;
  $("add-debt").hidden = !session.canWrite;

  $("debts").replaceChildren(...debts.map(debt => {
    const item = element("li", undefined, debt.isVoided || debt.outstanding === 0 ? "dim" : "");
    const state = debt.isVoided ? "İptal: " + (debt.voidReason || "")
      : debt.outstanding === 0 ? "Kapandı" : (debt.isOverdue ? "Gecikmiş · vade " : "Açık · vade ") + day(debt.dueDate);
    item.append(line(debt.description || "Borç #" + debt.id, lira(debt.amount)),
      element("div", day(debt.date) + " · kalan " + lira(debt.outstanding), "muted"),
      element("div", state, debt.isOverdue ? "warning" : "muted"));
    if (session.canWrite && !debt.isVoided) {
      const actions = element("div", undefined, "row-actions");
      if (debt.outstanding > 0) {
        actions.append(writeButton("Kapat", {
          title: "Borcu kapat", fields: [], path: `/api/debts/${debt.id}/settle`,
          // The server collects only if this is still what remains.
          extra: { outstanding: String(debt.outstanding) },
          summary: (v, person) => `${person} hesabının ${lira(debt.outstanding)} borcu tahsil edilip kapatılacak`
        }));
      }
      actions.append(writeButton("Vade", {
        title: "Vade değiştir", fields: ["dueDate", "reason"], dueLabel: "Yeni vade", values: { dueDate: debt.dueDate },
        path: `/api/debts/${debt.id}/due-date`,
        summary: (v, person) => `${person} hesabının vadesi ${day(debt.dueDate)} → ${v.dueDate ? day(v.dueDate) : "?"}`
      }));
      if (debt.canVoid) {
        actions.append(writeButton("İptal et", {
          title: "Borcu iptal et", fields: ["reason"], path: `/api/debts/${debt.id}/void`,
          summary: (v, person) => `${person} hesabının ${lira(debt.amount)} borcu iptal edilecek`
        }));
      }
      item.append(actions);
    }
    return item;
  }));
  if (!debts.length) $("debts").append(element("li", "Borç kaydı yok.", "muted"));

  $("payments").replaceChildren(...payments.map(payment => {
    const item = element("li", undefined, payment.isReversed ? "dim" : "");
    item.append(line(day(payment.date), lira(payment.amount)));
    for (const part of payment.allocations)
      item.append(element("div", (part.description || "Borç #" + part.debtId) + ": " + lira(part.amount), "muted"));
    if (payment.isReversed) item.append(element("div", "Geri alındı: " + (payment.reversalReason || ""), "muted"));
    else if (session.canWrite) {
      const actions = element("div", undefined, "row-actions");
      actions.append(writeButton("Geri al", {
        title: "Tahsilatı geri al", fields: ["reason"], path: `/api/payments/${payment.id}/reverse`,
        summary: (v, person) => `${person} hesabının ${day(payment.date)} tarihli ${lira(payment.amount)} tahsilatı geri alınacak`
      }));
      item.append(actions);
    }
    return item;
  }));
  if (!payments.length) $("payments").append(element("li", "Tahsilat kaydı yok.", "muted"));

  $("relatives-title").hidden = !relatives.length;
  $("relatives").replaceChildren(...relatives.map(r => {
    const open = button(undefined, () => openAccount(r.id), "row-button");
    open.append(line(r.name, lira(r.balance)), element("div", r.phone || "", "muted"));
    const item = element("li", undefined, "button-row");
    item.append(open);
    return item;
  }));
  $("changes-title").hidden = !dueDateChanges.length;
  $("changes").replaceChildren(...dueDateChanges.map(c =>
    element("li", `Borç #${c.debtId}: ${day(c.oldDueDate)} → ${day(c.newDueDate)} · ${c.reason}`, "muted")));
}

// A button that opens a write form; it stays disabled while the data may be out of date.
function writeButton(text, options) {
  const node = button(text, () => openSheet(options));
  node.dataset.write = "1";
  node.disabled = unsureSince !== null;
  return node;
}

// One sheet for every write: fill in, read the summary, then confirm.
function openSheet(options) {
  if (unsureSince !== null) return;
  // Who and which ledger are fixed now; later refreshes do not change an open form.
  const data = customerId === null ? overview : account;
  sheet = { ...options, confirming: false, key: null, ledger: data.ledger, person: customerId === null ? "" : who() };
  notice("");
  const form = $("sheet-form");
  form.reset();
  form.querySelector(".error").textContent = "";
  $("sheet-title").textContent = options.title;
  for (const label of $("fields").children) label.hidden = !options.fields.includes(label.dataset.field);
  form.querySelector("[data-field=dueDate] span").textContent = options.dueLabel || "Vade (boşsa 30 gün)";
  if (options.fields.includes("date")) {
    form.elements.date.value = session.today;
    form.elements.date.max = session.today;
  }
  for (const [name, value] of Object.entries(options.values || {})) form.elements[name].value = value;
  if (options.fields.length) editSheet();
  else confirmSheet();
  $("sheet").showModal();
}

function editSheet() {
  sheet.confirming = false;
  $("fields").hidden = false;
  $("summary-text").hidden = true;
  $("sheet-form").querySelector(".error").textContent = "";
  $("sheet-submit").textContent = "Devam";
  $("sheet-cancel").textContent = "Vazgeç";
}

function values() {
  return Object.fromEntries(sheet.fields.map(name => [name, $("sheet-form").elements[name].value.trim()]));
}

function confirmSheet() {
  sheet.confirming = true;
  // A new key for each confirmed entry; a double tap reuses it.
  sheet.key = newKey();
  $("fields").hidden = true;
  $("summary-text").textContent = sheet.summary(values(), sheet.person) + ". Onaylıyor musunuz?";
  $("summary-text").hidden = false;
  $("sheet-submit").textContent = "Kaydet";
  $("sheet-cancel").textContent = sheet.fields.length ? "Düzelt" : "Vazgeç";
}

async function submitSheet() {
  if (sending) return;
  if (!sheet.confirming) return confirmSheet();
  sending = true;
  $("sheet-submit").disabled = $("sheet-cancel").disabled = true;
  notice("");
  try {
    const result = await request(sheet.path, { ...values(), ...sheet.extra }, sheet.key, sheet.ledger);
    $("sheet").close();
    const fresh = await (sheet.created ? openAccount(result.id) : load());
    notice(fresh ? "Kaydedildi." : "Kaydedildi, ancak ekran yenilenemedi. Yeniden girmeyin; bağlantı gelince hesabı kontrol edin.");
  } catch (error) {
    if (error.status === 401) showPairing();
    else if (error.status === 412) {
      // Refused before writing: show what the ledger holds now.
      $("sheet").close();
      rendered = "";
      await load();
      notice(error.message);
    } else if (!error.status || error.status === 500 || error.status === 409) {
      // The outcome is unknown: never resend; show the account so it can be checked.
      $("sheet").close();
      unsureSince = loadNumber;
      lockWrites();
      notice("Kaydın sonucu belirsiz. Tekrar girmeden önce hesabı kontrol edin.");
      rendered = "";
      await load();
    } else {
      if (sheet.fields.length) editSheet();
      $("sheet-form").querySelector(".error").textContent = error.message;
    }
  } finally {
    sending = false;
    $("sheet-submit").disabled = $("sheet-cancel").disabled = false;
  }
}

$("sheet-form").addEventListener("submit", event => { event.preventDefault(); submitSheet(); });
$("sheet-cancel").addEventListener("click", () => {
  if (sheet.confirming && sheet.fields.length) editSheet();
  else $("sheet").close();
});
$("sheet").addEventListener("cancel", event => { if (sending) event.preventDefault(); });

$("take-payment").addEventListener("click", () => {
  const id = account.customer.id;
  openSheet({
    title: "Tahsilat al", fields: ["amount", "date"], path: `/api/customers/${id}/payments`,
    summary: (v, person) => `${person} hesabına ${v.amount || "?"} ₺ tahsilat` + (v.date && v.date !== session.today ? ` (${day(v.date)})` : "")
  });
});
$("add-debt").addEventListener("click", () => {
  const id = account.customer.id;
  openSheet({
    title: "Borç ekle", fields: ["amount", "description", "date", "dueDate"], path: `/api/customers/${id}/debts`,
    summary: (v, person) => `${person} hesabına ${v.amount || "?"} ₺ borç` + (v.date ? ` (${day(v.date)})` : "")
  });
});
$("new-customer").addEventListener("click", () => openSheet({
  title: "Yeni müşteri", fields: ["name", "phone"], path: "/api/customers", created: true,
  summary: v => `Yeni müşteri: ${v.name || "?"} · ${v.phone || "?"}`
}));

for (const id of ["back", "loading-back"]) $(id).addEventListener("click", () => { notice(""); openList(); });
$("search").addEventListener("input", () => { if (overview) renderCustomers(); });
for (const tab of document.querySelectorAll("[data-filter]")) {
  tab.addEventListener("click", () => {
    filter = tab.dataset.filter;
    for (const other of document.querySelectorAll("[data-filter]")) other.classList.toggle("active", other === tab);
    if (overview) renderCustomers();
  });
}

$("pair-form").addEventListener("submit", async event => {
  event.preventDefault();
  const form = $("pair-form");
  const submit = form.querySelector("button");
  if (submit.disabled) return;
  submit.disabled = true;
  form.querySelector(".error").textContent = "";
  try {
    await request("/api/pair", { code: $("pair-code").value.replace(/\s/g, ""), name: $("pair-name").value });
    $("pair-code").value = "";
    notice("");
    openList();
  } catch (error) {
    form.querySelector(".error").textContent = error.status ? error.message : "Bilgisayara ulaşılamadı.";
  } finally {
    submit.disabled = false;
  }
});

function start() {
  // The QR code carries the pairing code in the fragment, which is never sent to the server.
  const code = new URLSearchParams(location.hash.slice(1)).get("kod");
  if (code) {
    history.replaceState(null, "", location.pathname);
    showPairing();
    $("pair-code").value = code;
  } else {
    load();
  }
}

window.addEventListener("hashchange", start);
document.addEventListener("visibilitychange", () => { if (!document.hidden && session) load(); });
// Refreshing only redraws lists, so an open form and its typed text stay untouched.
setInterval(() => { if (!document.hidden && !sending && $("pair-screen").hidden) load(); }, 15000);
start();
