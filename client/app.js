const API_BASE = window.API_BASE || "/api";
const HUB_URL = window.HUB_URL || "/hubs/orders";

const STATUS_LABELS = {
  Pending: "Chờ bếp",
  Preparing: "Đang nấu",
  Ready: "Sẵn sàng",
  Cancelled: "Đã huỷ",
};

const CATEGORY_LABELS = {
  Main: "Món chính",
  Side: "Món phụ",
  Drink: "Đồ uống",
};

const CATEGORY_RANK = { Main: 0, Side: 1, Drink: 2 };

const EMPTY_BOARD_TEXT = {
  Pending: "Chưa có phiếu chờ",
  Preparing: "Bếp đang rảnh",
  Ready: "Chưa có món ra bàn",
  Cancelled: "Không có phiếu huỷ",
};

const state = {
  menu: [],
  activeCategory: "",
  cart: new Map(),
  orders: [],
  selectedOrderId: null,
  joinedOrderId: null,
  hasLiveLog: false,
};

let connection = null;
let toastTimer = null;

function formatPrice(value) {
  return Number(value).toLocaleString("vi-VN") + " ₫";
}

function formatTime(iso) {
  return new Date(iso).toLocaleTimeString("vi-VN");
}

function escapeHtml(text) {
  const div = document.createElement("div");
  div.textContent = text ?? "";
  return div.innerHTML;
}

function statusText(status) {
  return STATUS_LABELS[status] || status;
}

function showToast(message) {
  const el = document.getElementById("toast");
  el.textContent = message;
  el.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => {
    el.hidden = true;
  }, 3500);
}

function appendLog(text) {
  const list = document.getElementById("realtime-log");
  if (!state.hasLiveLog) {
    list.innerHTML = "";
    state.hasLiveLog = true;
  }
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
  const query = state.activeCategory ? `?category=${encodeURIComponent(state.activeCategory)}` : "";
  const items = await fetchJson(`${API_BASE}/menu${query}`);
  // Display dishes in natural restaurant course order (Main -> Side -> Drink).
  state.menu = items.sort((a, b) =>
    (CATEGORY_RANK[a.category] ?? 9) - (CATEGORY_RANK[b.category] ?? 9) || a.name.localeCompare(b.name, "vi")
  );
  renderMenu();
}

function renderMenu() {
  const grid = document.getElementById("menu-grid");
  if (state.menu.length === 0) {
    grid.innerHTML = '<div class="empty">Không có món nào trong danh mục này.</div>';
    return;
  }

  grid.innerHTML = state.menu.map((item) => {
    const qty = state.cart.get(item.id)?.quantity || 0;
    const btnLabel = !item.isAvailable ? "Hết món" : qty > 0 ? `+ Thêm (${qty})` : "+ Chọn";
    return `
      <article class="dish-card ${qty > 0 ? "in-cart" : ""}">
        <div>
          <div class="dish-top">
            <span class="dish-name">${escapeHtml(item.name)}</span>
            <span class="dish-cat">${escapeHtml(CATEGORY_LABELS[item.category] || item.category)}</span>
          </div>
          <p class="dish-desc">${escapeHtml(item.description)}</p>
        </div>
        <div class="dish-foot">
          <div>
            <span class="dish-price">${formatPrice(item.price)}</span>
            <span class="dish-prep">~${item.prepTimeSeconds}s</span>
          </div>
          <button type="button" class="btn sm ${qty > 0 ? "primary" : ""}" data-add="${item.id}" ${item.isAvailable ? "" : "disabled"}>
            ${btnLabel}
          </button>
        </div>
      </article>
    `;
  }).join("");
}

function addToCart(menuItemId) {
  const item = state.menu.find((m) => m.id === menuItemId);
  if (!item) return;

  const current = state.cart.get(menuItemId) || { item, quantity: 0 };
  current.quantity += 1;
  state.cart.set(menuItemId, current);
  renderCart();
  renderMenu();
}

function updateCartQty(menuItemId, delta) {
  const entry = state.cart.get(menuItemId);
  if (!entry) return;
  entry.quantity += delta;
  if (entry.quantity <= 0) {
    state.cart.delete(menuItemId);
  }
  renderCart();
  renderMenu();
}

function renderCart() {
  const list = document.getElementById("cart-list");
  let total = 0;
  let itemCount = 0;

  if (state.cart.size === 0) {
    list.innerHTML = '<li class="empty">Chưa chọn món nào.</li>';
    document.getElementById("cart-total").textContent = "0 ₫";
    document.getElementById("cart-count").textContent = "0 món";
    return;
  }

  const rows = [];
  for (const [id, entry] of state.cart.entries()) {
    total += entry.item.price * entry.quantity;
    itemCount += entry.quantity;
    rows.push(`
      <li>
        <div>
          <strong>${escapeHtml(entry.item.name)}</strong>
          <div class="meta">${formatPrice(entry.item.price)} × ${entry.quantity}</div>
        </div>
        <span class="qty-controls">
          <button type="button" class="btn" data-qty="${id}" data-delta="-1" aria-label="Giảm số lượng">-</button>
          <span>${entry.quantity}</span>
          <button type="button" class="btn" data-qty="${id}" data-delta="1" aria-label="Tăng số lượng">+</button>
        </span>
      </li>
    `);
  }

  list.innerHTML = rows.join("");
  document.getElementById("cart-total").textContent = formatPrice(total);
  document.getElementById("cart-count").textContent = `${itemCount} món`;
}

async function submitOrder(event) {
  event.preventDefault();
  const errorBox = document.getElementById("form-error");
  errorBox.hidden = true;

  if (state.cart.size === 0) {
    errorBox.textContent = "Vui lòng chọn ít nhất 1 món ăn trước khi gửi xuống bếp.";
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
    renderMenu();

    await loadOrders();
    await selectOrder(created.id);
    showToast(`Đã gửi phiếu ${created.orderCode} xuống bếp`);
    appendLog(`Gửi phiếu ${created.orderCode} (${statusText(created.status)})`);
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
    tbody.innerHTML = '<tr><td colspan="5" class="empty">Chưa có phiếu đơn nào.</td></tr>';
    return;
  }

  tbody.innerHTML = state.orders.map((o) => `
    <tr class="clickable ${o.id === state.selectedOrderId ? "selected" : ""}" data-order="${o.id}">
      <td class="code">${escapeHtml(o.orderCode)}</td>
      <td>${escapeHtml(o.customerName)}</td>
      <td>${o.totalItems}</td>
      <td><span class="status status-${escapeHtml(o.status)}">${escapeHtml(statusText(o.status))}</span></td>
      <td>${formatTime(o.createdAt)}</td>
    </tr>
  `).join("");
}

function renderBoard() {
  const statuses = ["Pending", "Preparing", "Ready", "Cancelled"];
  for (const s of statuses) {
    const items = state.orders.filter((o) => o.status === s);
    document.getElementById(`count-${s}`).textContent = String(items.length);

    const col = document.getElementById(`col-${s}`);
    if (items.length === 0) {
      col.innerHTML = `<div class="kds-empty">${EMPTY_BOARD_TEXT[s]}</div>`;
      continue;
    }

    col.innerHTML = items.map((o) => `
      <div class="kds-ticket ticket-${escapeHtml(o.status)}" data-ticket="${o.id}">
        <div class="kds-ticket-top">
          <span class="code">${escapeHtml(o.orderCode)}</span>
          <span class="meta">${formatTime(o.createdAt)}</span>
        </div>
        <div><strong>${escapeHtml(o.customerName)}</strong></div>
        <div class="meta">${o.totalItems} món · ${formatPrice(o.totalAmount)}</div>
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

function renderProgressSteps(status) {
  if (status === "Cancelled") {
    return '<div class="cancelled-banner">Phiếu đơn đã bị huỷ</div>';
  }

  const order = ["Pending", "Preparing", "Ready"];
  const idx = order.indexOf(status);

  return `
    <div class="steps">
      ${order.map((step, i) => {
        const cls = i < idx || (i === idx && status === "Ready") ? "done" : i === idx ? "current" : "";
        return `<div class="step ${cls}">${statusText(step)}</div>`;
      }).join("")}
    </div>
  `;
}

function renderOrderDetail(order) {
  const container = document.getElementById("order-detail");
  const canCancel = order.status === "Pending";

  const itemsHtml = order.items.map((i) =>
    `<li>${escapeHtml(i.menuItemName)} × ${i.quantity} — <strong>${formatPrice(i.unitPrice * i.quantity)}</strong></li>`
  ).join("");

  const historyHtml = order.statusHistories.map((h) =>
    `<li><span class="status status-${escapeHtml(h.status)}">${escapeHtml(statusText(h.status))}</span> <span class="meta">${formatTime(h.changedAt)}</span> · ${escapeHtml(h.note)}</li>`
  ).join("");

  container.className = "";
  container.innerHTML = `
    <div class="detail-head">
      <span class="code">${escapeHtml(order.orderCode)}</span>
      <span class="status status-${escapeHtml(order.status)}">${escapeHtml(statusText(order.status))}</span>
    </div>
    <div class="meta">Khách: <strong>${escapeHtml(order.customerName)}</strong> ${order.customerPhone ? `(${escapeHtml(order.customerPhone)})` : ""}</div>
    <div class="meta">Giờ gọi: ${formatTime(order.createdAt)} · Tổng tiền: <strong>${formatPrice(order.totalAmount)}</strong></div>
    ${order.note ? `<div class="meta">Ghi chú bếp: ${escapeHtml(order.note)}</div>` : ""}
    ${renderProgressSteps(order.status)}
    <h3>Món đã gọi</h3>
    <ul class="history-list">${itemsHtml}</ul>
    <h3>Lịch sử xử lý</h3>
    <ul class="history-list">${historyHtml}</ul>
    ${canCancel ? `<div style="margin-top:12px;"><button type="button" class="btn danger" data-cancel="${order.id}" data-code="${escapeHtml(order.orderCode)}">Huỷ phiếu đơn</button></div>` : ""}
  `;
}

async function cancelOrder(orderId, orderCode) {
  if (!window.confirm(`Xác nhận huỷ phiếu ${orderCode}?`))
    return;

  try {
    const updated = await fetchJson(`${API_BASE}/orders/${orderId}/cancel`, { method: "PATCH" });
    renderOrderDetail(updated);
    await loadOrders();
    showToast(`Đã huỷ phiếu ${updated.orderCode}`);
    appendLog(`Huỷ phiếu ${updated.orderCode}`);
  } catch (err) {
    showToast(err.message);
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
    appendLog(`${evt.orderCode} (${evt.customerName}) -> ${statusText(evt.status)}`);
    if (evt.status === "Ready") {
      showToast(`Phiếu ${evt.orderCode} đã sẵn sàng phục vụ`);
    }
    await loadOrders();
    if (state.selectedOrderId === evt.orderId) {
      const detail = await fetchJson(`${API_BASE}/orders/${evt.orderId}`);
      renderOrderDetail(detail);
    }
  });

  connection.onreconnecting(() => setWsBadge(false, "Đang nối lại..."));
  connection.onclose(() => setWsBadge(false, "Mất kết nối"));
  connection.onreconnected(async () => {
    setWsBadge(true, "Bếp trực tuyến");
    await connection.invoke("JoinAllOrders").catch(() => {});
    if (state.selectedOrderId) {
      await connection.invoke("JoinOrder", state.selectedOrderId).catch(() => {});
    }
  });

  try {
    await connection.start();
    setWsBadge(true, "Bếp trực tuyến");
    await connection.invoke("JoinAllOrders");
  } catch {
    setWsBadge(false, "Chưa kết nối");
    setTimeout(initSignalR, 3000);
  }
}

function switchTab(view) {
  const isOrder = view === "order";
  document.getElementById("tab-order").classList.toggle("active", isOrder);
  document.getElementById("tab-kitchen").classList.toggle("active", !isOrder);
  document.getElementById("view-order").hidden = !isOrder;
  document.getElementById("view-kitchen").hidden = isOrder;
  if (!isOrder) {
    loadOrders();
  }
}

function bindEvents() {
  document.getElementById("category-tabs").addEventListener("click", (e) => {
    const btn = e.target.closest("button[data-cat]");
    if (!btn) return;
    state.activeCategory = btn.dataset.cat;
    document.querySelectorAll("#category-tabs .filter-btn").forEach((el) => el.classList.toggle("active", el === btn));
    loadMenu();
  });

  document.getElementById("status-filter").addEventListener("change", loadOrders);
  document.getElementById("refresh-orders").addEventListener("click", loadOrders);
  document.getElementById("order-form").addEventListener("submit", submitOrder);

  document.getElementById("menu-grid").addEventListener("click", (e) => {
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
    if (btn) cancelOrder(btn.dataset.cancel, btn.dataset.code);
  });

  document.getElementById("view-kitchen").addEventListener("click", async (e) => {
    const ticket = e.target.closest("[data-ticket]");
    if (!ticket) return;
    switchTab("order");
    await selectOrder(ticket.dataset.ticket);
  });

  document.getElementById("tab-order").addEventListener("click", () => switchTab("order"));
  document.getElementById("tab-kitchen").addEventListener("click", () => switchTab("kitchen"));
}

(async function start() {
  bindEvents();
  renderCart();
  await Promise.all([loadMenu(), loadOrders()]).catch((err) => appendLog(`Lỗi tải dữ liệu: ${err.message}`));
  if (state.orders.length > 0 && !state.selectedOrderId) {
    await selectOrder(state.orders[0].id).catch(() => {});
  }
  await initSignalR();
})();
