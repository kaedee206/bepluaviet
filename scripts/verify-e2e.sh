#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:8090/api}"
RABBIT_API="${RABBIT_API:-http://localhost:15672/api}"

echo "1. Checking GET /menu..."
MENU_JSON=$(curl -fsS "${BASE_URL}/menu")
ITEM_ID=$(echo "$MENU_JSON" | python3 -c "import sys,json; data=json.load(sys.stdin); assert len(data)>0; print(data[0]['id'])")
echo "   OK - First menu item id: ${ITEM_ID}"

echo "2. Creating order 1 (expects Pending -> Preparing -> Ready)..."
ORDER1_JSON=$(curl -fsS -X POST "${BASE_URL}/orders" \
  -H "Content-Type: application/json" \
  -d "{\"customerName\":\"Nguyen Van A\",\"note\":\"Test FIFO 1\",\"items\":[{\"menuItemId\":\"${ITEM_ID}\",\"quantity\":1}]}")
ORDER1_ID=$(echo "$ORDER1_JSON" | python3 -c "import sys,json; d=json.load(sys.stdin); assert d['status']=='Pending'; print(d['id'])")
echo "   OK - Created order 1: ${ORDER1_ID}"

echo "3. Creating order 2 and cancelling while Pending..."
ORDER2_JSON=$(curl -fsS -X POST "${BASE_URL}/orders" \
  -H "Content-Type: application/json" \
  -d "{\"customerName\":\"Tran Thi B\",\"note\":\"Cancel test\",\"items\":[{\"menuItemId\":\"${ITEM_ID}\",\"quantity\":1}]}")
ORDER2_ID=$(echo "$ORDER2_JSON" | python3 -c "import sys,json; print(json.load(sys.stdin)['id'])")
CANCEL_JSON=$(curl -fsS -X PATCH "${BASE_URL}/orders/${ORDER2_ID}/cancel")
CANCEL_STATUS=$(echo "$CANCEL_JSON" | python3 -c "import sys,json; print(json.load(sys.stdin)['status'])")
echo "   OK - Order 2 status after cancel: ${CANCEL_STATUS}"

echo "4. Waiting for Kitchen Worker to finish order 1..."
FINAL_STATUS=""
for _ in $(seq 1 20); do
  DETAIL=$(curl -fsS "${BASE_URL}/orders/${ORDER1_ID}")
  FINAL_STATUS=$(echo "$DETAIL" | python3 -c "import sys,json; print(json.load(sys.stdin)['status'])")
  if [ "$FINAL_STATUS" = "Ready" ]; then
    break
  fi
  sleep 1
done

if [ "$FINAL_STATUS" != "Ready" ]; then
  echo "ERROR: Order 1 did not reach Ready (current: ${FINAL_STATUS})" >&2
  exit 1
fi

echo "   OK - Order 1 lifecycle:"
echo "$DETAIL" | python3 -c "import sys,json; d=json.load(sys.stdin); print('   ', ' -> '.join(h['status'] for h in d['statusHistories']))"

echo "5. Checking GET /orders..."
COUNT=$(curl -fsS "${BASE_URL}/orders" | python3 -c "import sys,json; print(len(json.load(sys.stdin)))")
echo "   OK - Total orders: ${COUNT}"

echo "6. Verifying RabbitMQ queues and exchange..."
curl -fsS -u guest:guest "${RABBIT_API}/queues/%2f/kitchen.orders.queue" > /dev/null
curl -fsS -u guest:guest "${RABBIT_API}/queues/%2f/kitchen.orders.dlq" > /dev/null
curl -fsS -u guest:guest "${RABBIT_API}/queues/%2f/notification.order-status.queue" > /dev/null
curl -fsS -u guest:guest "${RABBIT_API}/exchanges/%2f/order.events" > /dev/null
echo "   OK - RabbitMQ topology verified."

echo "ALL E2E CHECKS PASSED."
