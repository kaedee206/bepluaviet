# He thong Dat mon & Xu ly Don bep Realtime

He thong cho phep khach hang xem thuc don, tao don dat mon, day don qua hang doi RabbitMQ toi Kitchen Worker xu ly tuan tu va nhan thong bao trang thai theo thoi gian thuc.

## Kien truc

```text
Client (Web UI) -> Order API -> RabbitMQ (Work Queue) -> Kitchen Worker -> RabbitMQ (Pub/Sub) -> Notification Service -> Client
                       |                                       |
                       +--------------> PostgreSQL <-----------+
```

- `server/FoodOrder.Contracts`: DTO, `OrderStatus` (`Pending`, `Preparing`, `Ready`, `Cancelled`), message/event contracts.
- `server/FoodOrder.Data`: EF Core DbContext, entities va seed thuc don mac dinh.
- `server/Order.Api`: REST API + producer day don vao `kitchen.orders.queue` + phat event trang thai ban dau/huy don.
- `server/Kitchen.Worker`: Consumer doc `kitchen.orders.queue` theo FIFO (`prefetch=1`, manual ACK, DLQ), cap nhat DB va phat event len exchange `order.events`.
- `server/Notification.Service`: Subscribe `order.events` (`order.status.#`) va day thong bao realtime qua SignalR WebSocket (`/hubs/orders`).
- `client/`: Giao dien web co ban phuc vu qua Nginx reverse proxy (`/api/*`, `/hubs/*`).

## API chinh

- `GET /menu` — Xem danh sach mon an (ho tro `?category=Main&availableOnly=true`)
- `POST /orders` — Tao don dat mon moi
- `GET /orders` — Tra cuu danh sach don (ho tro `?status=Pending&customerName=...`)
- `GET /orders/{id}` — Tra cuu chi tiet don va lich su trang thai
- `PATCH /orders/{id}/cancel` — Huy don khi dang o trang thai `Pending`

## Chay nhanh bang Docker Compose

```bash
docker compose up -d --build
```

Sau khi khoi dong:
- Giao dien Web Client: `http://localhost:8090`
- Order API truc tiep: `http://localhost:5101/menu`
- RabbitMQ Management: `http://localhost:15672` (`guest` / `guest`)

## Kiem thu End-to-End

```bash
./scripts/verify-e2e.sh
```
