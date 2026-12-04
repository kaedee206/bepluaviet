const API_BASE = window.API_BASE || "/api";
const HUB_URL = window.HUB_URL || "/hubs/orders";

const state = {
  menu: [],
  cart: new Map(),
  orders: [],
  selectedOrderId: null,
  joinedOrderId: null,
};

let connection = null;

function formatPrice(value) {
  return Number(value).toLocaleString("vi-VN") + " d";
}

function formatTime(iso) {
  return new Date(iso).toLocaleTimeString("vi-VN");
}

function escapeHtml(text) {
  const div = document.createElement("div");
  div.textContent = text ?? "";
  return div.innerHTML;
}

function appendLog(text) {
  const list = document.getElementById("realtime-log");
  const li = document.createElement("li");
  li.textContent = `[${new Date().toLocaleTimeString("vi-VN")}] ${text}`;
  list.prepend(li);
  while (list.children.length > 25) {
    list.removeChild(list.lastChild);
  }
}

async function fetchJson(url, options = {}) {
  const resp = await fetch(url, options);
  const data = await resp.json().catch(() => ({}));
  if (!resp.ok) {
    throw new Error(data.error || `HTTP ${resp.status}`);
  }
  return data;
}

async function loadMenu() {
  const category = document.getElementById("category-filter").value;
  const query = category ? `?category=${encodeURIComponent(category)}` : "";
  state.menu = await fetchJson(`${API_BASE}/menu${query}`);
  renderMenu();
}

function renderMenu() {
  const tbody = document.getElementById("menu-body");
  tbody.innerHTML = state.menu.map((item) => `
    <tr>
      <td>
        <strong>${escapeHtml(item.name)}</strong>
        <div class="meta">${escapeHtml(item.description)}</div>
      </td>
      <td>${formatPrice(item.price)}</td>
      <td>${item.prepTimeSeconds}s</td>
      <td>
        <button type="button" class="btn" data-add="${item.id}" ${item.isAvailable ? "" : "disabled"}>
          ${item.isAvailable ? "+ Them" : "Het mon"}
        </button>
      </td>
    </tr>
  `).join("");
}

function addToCart(menuItemId) {
  const item = state.menu.find((m) => m.id === menuItemId);
  if (!item) return;

  const current = state.cart.get(menuItemId) || { item, quantity: 0 };
  current.quantity += 1;
  state.cart.set(menuItemId, current);
  renderCart();
}

function updateCartQty(menuItemId, delta) {
  const entry = state.cart.get(menuItemId);
  if (!entry) return;
  entry.quantity += delta;
  if (entry.quantity <= 0) {
    state.cart.delete(menuItemId);
  }
  renderCart();
}

function renderCart() {
  const list = document.getElementById("cart-list");
  let total = 0;

  if (state.cart.size === 0) {
    list.innerHTML = '<li class="empty">Chua chon mon nao.</li>';
    document.getElementById("cart-total").textContent = "0 d";
    return;
  }

  const rows = [];
  for (const [id, entry] of state.cart.entries()) {
    total += entry.item.price * entry.quantity;
    rows.push(`
      <li>
        <span>${escapeHtml(entry.item.name)} x ${entry.quantity}</span>
        <span>
          <button type="button" class="btn" data-qty="${id}" data-delta="-1">-</button>
          <button type="button" class="btn" data-qty="${id}" data-delta="1">+</button>
        </span>
      </li>
    `);
  }

  list.innerHTML = rows.join("");
  document.getElementById("cart-total").textContent = formatPrice(total);
}

async function submitOrder(event) {
  event.preventDefault();
  const errorBox = document.getElementById("form-error");
  errorBox.hidden = true;

  if (state.cart.size === 0) {
    errorBox.textContent = "Vui long chon it nhat 1 mon an.";
    errorBox.hidden = false;
    return;
  }

  const payload = {
    customerName: document.getElementById("customer-name").value.trim(),
    customerPhone: document.getElementById("customer-phone").value.trim() || null,
    note: document.getElementById("order-note").value.trim() || null,
    items: Array.from(state.cart.entries()).map(([menuItemId, entry]) => ({
      menuItemId,
      quantity: entry.quantity,
    })),
  };

  try {
    const created = await fetchJson(`${API_BASE}/orders`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    });

    state.cart.clear();
    document.getElementById("order-note").value = "";
    renderCart();

    await loadOrders();
    await selectOrder(created.id);
    appendLog(`Da tao don ${created.orderCode} (${created.status})`);
  } catch (err) {
    errorBox.textContent = err.message;
    errorBox.hidden = false;
  }
}

async function loadOrders() {
  const status = document.getElementById("status-filter").value;
  const query = status ? `?status=${encodeURIComponent(status)}` : "";
  state.orders = await fetchJson(`${API_BASE}/orders${query}`);
  renderOrders();
  renderBoard();
}

function renderOrders() {
  const tbody = document.getElementById("orders-body");
  if (state.orders.length === 0) {
    tbody.innerHTML = '<tr><td colspan="5" class="empty">Chua co don hang nao.</td></tr>';
    return;
  }

  tbody.innerHTML = state.orders.map((o) => `
    <tr class="clickable ${o.id === state.selectedOrderId ? "selected" : ""}" data-order="${o.id}">
      <td><strong>${escapeHtml(o.orderCode)}</strong></td>
      <td>${escapeHtml(o.customerName)}</td>
      <td>${o.totalItems}</td>
      <td><span class="status status-${escapeHtml(o.status)}">${escapeHtml(o.status)}</span></td>
      <td>${formatTime(o.createdAt)}</td>
    </tr>
  `).join("");
}

function renderBoard() {
  const statuses = ["Pending", "Preparing", "Ready", "Cancelled"];
  for (const s of statuses) {
    const col = document.getElementById(`col-${s}`);
    const items = state.orders.filter((o) => o.status === s);
    if (items.length === 0) {
      col.innerHTML = '<div class="empty">Trong</div>';
      continue;
    }
    col.innerHTML = items.map((o) => `
      <div class="board-card">
        <div><strong>${escapeHtml(o.orderCode)}</strong></div>
        <div>${escapeHtml(o.customerName)} (${o.totalItems} mon)</div>
        <div class="meta">${formatTime(o.createdAt)} - ${formatPrice(o.totalAmount)}</div>
      </div>
    `).join("");
  }
}

async function selectOrder(orderId) {
  if (connection && connection.state === signalR.HubConnectionState.Connected) {
    if (state.joinedOrderId && state.joinedOrderId !== orderId) {
      await connection.invoke("LeaveOrder", state.joinedOrderId).catch(() => {});
    }
    await connection.invoke("JoinOrder", orderId).catch(() => {});
    state.joinedOrderId = orderId;
  }

  state.selectedOrderId = orderId;
  renderOrders();

  const detail = await fetchJson(`${API_BASE}/orders/${orderId}`);
  renderOrderDetail(detail);
}

function renderOrderDetail(order) {
  const container = document.getElementById("order-detail");
  const canCancel = order.status === "Pending";

  const itemsHtml = order.items.map((i) =>
    `<li>${escapeHtml(i.menuItemName)} x ${i.quantity} - ${formatPrice(i.unitPrice * i.quantity)}</li>`
  ).join("");

  const historyHtml = order.statusHistories.map((h) =>
    `<li><span class="status status-${escapeHtml(h.status)}">${escapeHtml(h.status)}</span> ${formatTime(h.changedAt)} - ${escapeHtml(h.note)}</li>`
  ).join("");

  container.className = "";
  container.innerHTML = `
    <div><strong>${escapeHtml(order.orderCode)}</strong> <span class="status status-${escapeHtml(order.status)}">${escapeHtml(order.status)}</span></div>
    <div class="meta">Khach: ${escapeHtml(order.customerName)} ${order.customerPhone ? `(${escapeHtml(order.customerPhone)})` : ""}</div>
    <div class="meta">Dat luc: ${formatTime(order.createdAt)} | Tong: <strong>${formatPrice(order.totalAmount)}</strong></div>
    ${order.note ? `<div class="meta">Ghi chu: ${escapeHtml(order.note)}</div>` : ""}
    <h3>Mon da dat</h3>
    <ul class="history-list">${itemsHtml}</ul>
    <h3>Lich su trang thai</h3>
    <ul class="history-list">${historyHtml}</ul>
    ${canCancel ? `<div style="margin-top:10px;"><button id="cancel-order-btn" type="button" class="btn danger" data-cancel="${order.id}">Huy don</button></div>` : ""}
  `;
}

async function cancelOrder(orderId) {
  try {
    const updated = await fetchJson(`${API_BASE}/orders/${orderId}/cancel`, { method: "PATCH" });
    renderOrderDetail(updated);
    await loadOrders();
    appendLog(`Da huy don ${updated.orderCode}`);
  } catch (err) {
    alert(err.message);
  }
}

function setWsBadge(connected, label) {
  const badge = document.getElementById("ws-status");
  badge.textContent = label;
  badge.className = `ws-badge ${connected ? "connected" : "disconnected"}`;
}

async function initSignalR() {
  connection = new signalR.HubConnectionBuilder()
    .withUrl(HUB_URL)
    .withAutomaticReconnect()
    .build();

  connection.on("OrderStatusUpdated", async (evt) => {
    appendLog(`${evt.orderCode} (${evt.customerName}): ${evt.status} - ${evt.message}`);
    await loadOrders();
    if (state.selectedOrderId === evt.orderId) {
      const detail = await fetchJson(`${API_BASE}/orders/${evt.orderId}`);
      renderOrderDetail(detail);
    }
  });

  connection.onreconnecting(() => setWsBadge(false, "Realtime: Dang ket noi lai..."));
  connection.onclose(() => setWsBadge(false, "Realtime: Mat ket noi"));
  connection.onreconnected(async () => {
    setWsBadge(true, "Realtime: Da ket noi");
    await connection.invoke("JoinAllOrders").catch(() => {});
    if (state.selectedOrderId) {
      await connection.invoke("JoinOrder", state.selectedOrderId).catch(() => {});
    }
  });

  try {
    await connection.start();
    setWsBadge(true, "Realtime: Da ket noi");
    await connection.invoke("JoinAllOrders");
  } catch {
    setWsBadge(false, "Realtime: Chua ket noi");
    setTimeout(initSignalR, 3000);
  }
}

function bindEvents() {
  document.getElementById("category-filter").addEventListener("change", loadMenu);
  document.getElementById("status-filter").addEventListener("change", loadOrders);
  document.getElementById("refresh-orders").addEventListener("click", loadOrders);
  document.getElementById("order-form").addEventListener("submit", submitOrder);

  document.getElementById("menu-body").addEventListener("click", (e) => {
    const btn = e.target.closest("button[data-add]");
    if (btn) addToCart(btn.dataset.add);
  });

  document.getElementById("cart-list").addEventListener("click", (e) => {
    const btn = e.target.closest("button[data-qty]");
    if (btn) updateCartQty(btn.dataset.qty, Number(btn.dataset.delta));
  });

  document.getElementById("orders-body").addEventListener("click", (e) => {
    const row = e.target.closest("tr[data-order]");
    if (row) selectOrder(row.dataset.order);
  });

  document.getElementById("order-detail").addEventListener("click", (e) => {
    const btn = e.target.closest("button[data-cancel]");
    if (btn) cancelOrder(btn.dataset.cancel);
  });

  document.getElementById("tab-order").addEventListener("click", () => {
    document.getElementById("tab-order").classList.add("active");
    document.getElementById("tab-kitchen").classList.remove("active");
    document.getElementById("view-order").hidden = false;
    document.getElementById("view-kitchen").hidden = true;
  });

  document.getElementById("tab-kitchen").addEventListener("click", () => {
    document.getElementById("tab-kitchen").classList.add("active");
    document.getElementById("tab-order").classList.remove("active");
    document.getElementById("view-kitchen").hidden = false;
    document.getElementById("view-order").hidden = true;
    loadOrders();
  });
}

(async function start() {
  bindEvents();
  renderCart();
  await Promise.all([loadMenu(), loadOrders()]).catch((err) => appendLog(`Loi tai du lieu: ${err.message}`));
  await initSignalR();
})();
