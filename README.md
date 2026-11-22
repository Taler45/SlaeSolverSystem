# SlaeSolverSystem

Користувач реєструється, створює задачу (вказує розмір системи або вводить свою матрицю) і бачить, як вона рахується. Запити приходять на балансувальник, а він розкидає їх між серверами. Задачі стають у спільну чергу в базі даних, і рахує їх той сервер, у якого є вільне місце. Матриці та результати зберігаються в S3-сховищі (SeaweedFS).

Є автомасштабування: якщо всі сервери довго зайняті, балансувальник сам вмикає ще один сервер (srv3, потім srv4), а коли той простоює, вимикає його.

## Що всередині

- `loadbalancer/` - балансувальник навантаження, також віддає фронтенд і керує автомасштабуванням
- `backend/` - сервер (API + фоновий обробник задач), запускається в кількох екземплярах
- `frontend/` - сторінки на HTML/JS
- PostgreSQL - користувачі та задачі
- SeaweedFS - файли з матрицями і результатами
- `docker-compose.yml`, `backend/Dockerfile`, `loadbalancer/Dockerfile` - запуск усього в Docker

Використано: .NET 10, ASP.NET Core, EF Core, PostgreSQL, SeaweedFS, Docker.

## Як запустити (Docker)

Так запускається все разом однією командою: база, SeaweedFS, два сервери і балансувальник.

### Що потрібно встановити

- Docker Desktop (з WSL 2)
- .NET 10 SDK - тільки щоб зробити сертифікат для HTTPS

### Файли .env

Вони не лежать у репозиторії, їх треба створити самому.

`backend/SlaeSolver.API/.env`:

```
ConnectionStrings__SlaeSolverContext=Host=localhost;Port=5432;Database=slae;Username=postgres;Password=...
Jwt__SecretKey=...
Server__InternalApiKey=...
AWS_ACCESS_KEY_ID=...
AWS_SECRET_ACCESS_KEY=...
```

`loadbalancer/LoadBalancer.API/.env`:

```
Jwt__SecretKey=...                # такий самий, як у backend
LoadBalancer__InternalApiKey=...  # такий самий, як Server__InternalApiKey
```

`.env` у корені репозиторію (поруч з `docker-compose.yml`):

```
POSTGRES_PASSWORD=...
CERT_PASSWORD=...
```

У Docker рядок підключення до бази і адреса S3 з `backend/SlaeSolver.API/.env` не використовуються, їх перекриває `docker-compose.yml` (там база - це контейнер `postgres`, а S3 - `seaweedfs`).

### s3.json для SeaweedFS

Створити `C:\seaweed\s3.json`:

```json
{
  "identities": [
    {
      "name": "slae-server",
      "credentials": [ { "accessKey": "...", "secretKey": "..." } ],
      "actions": ["Read", "Write", "List"]
    }
  ]
}
```

Ключі тут мають бути ті самі, що `AWS_ACCESS_KEY_ID` і `AWS_SECRET_ACCESS_KEY` у `backend/SlaeSolver.API/.env`. Docker бере цей файл прямо звідси.

### Сертифікат для HTTPS

```
mkdir docker\certs
dotnet dev-certs https -ep docker\certs\lb.pfx -p ПАРОЛЬ
dotnet dev-certs https --trust
```

Пароль той самий, що `CERT_PASSWORD` у кореневому `.env`.

### Запуск

```
docker compose up -d --build
docker compose --profile extra create srv3 srv4
```

Перша команда збирає образи і запускає 5 контейнерів: `slae-postgres`, `slae-seaweedfs`, `slae-srv1`, `slae-srv2`, `slae-lb`. Друга тільки створює `slae-srv3` і `slae-srv4`, але не запускає їх - їх потім вмикає балансувальник.

Таблиці в базі створюються самі при старті сервера.

Перший раз треба створити бакет:

```
docker exec -it slae-seaweedfs weed shell
s3.bucket.create -name slae-storage
exit
```

Сайт відкривається на https://localhost:7127 (http://localhost:5118 перекидає туди ж).

### Адмінка

Зареєструватися на сайті, а потім у базі змінити собі роль:

```
docker exec -it slae-postgres psql -U postgres -d slae
```

```sql
UPDATE "Users" SET "Role" = 'Admin' WHERE "Email" = 'твій email';
\q
```

Після цього вийти з акаунта і зайти знову.

### Як перевірити автомасштабування

1. Відкрити логи балансувальника: `docker logs -f slae-lb`
2. З двох акаунтів створити по 3 задачі з n = 2000 (у одного користувача максимум 3 активні задачі).
3. Коли всі сервери зайняті 10 с, у логах буде `Усі сервери зайняті - запускаю srv3`, а в `docker ps` з'явиться `slae-srv3`.
4. Коли все дорахується і srv3 простоїть 60 с, він вимкнеться сам.

### Корисні команди

```
docker ps                              # що запущено
docker logs -f slae-lb                 # логи балансувальника
docker compose up -d --build           # перезібрати після зміни коду
docker compose --profile extra stop    # зупинити все
docker compose --profile extra down    # зупинити і видалити контейнери (дані в базі лишаються)
```

`docker compose down -v` видаляє ще й базу і файли, тому так краще не робити.

## Як запустити без Docker

Так запускається для розробки. Автомасштабування тут вимкнене.

### Що потрібно встановити

- .NET 10 SDK
- PostgreSQL
- SeaweedFS (`weed.exe` з релізів на GitHub), я поклав його в `C:\seaweed`
- `dotnet dev-certs https --trust`

Файли `.env` і `s3.json` ті самі, що вище.

### SeaweedFS

```
cd C:\seaweed
.\weed.exe server -dir="C:\seaweed-data" -s3 -s3.config="C:\seaweed\s3.json"
```

Перший раз треба створити бакет:

```
.\weed.exe shell
s3.bucket.create -name slae-storage
```

### Запуск

Кожне в окремому терміналі:

```
cd backend\SlaeSolver.API
dotnet run --launch-profile srv1

cd backend\SlaeSolver.API
dotnet run --launch-profile srv2

cd loadbalancer\LoadBalancer.API
dotnet run --launch-profile https
```

Сайт відкривається на https://localhost:7127

Це окрема база (локальний PostgreSQL), не та, що в Docker, тому акаунти там свої. Адмінку робиш так само:

```sql
UPDATE "Users" SET "Role" = 'Admin' WHERE "Email" = 'твій email';
```