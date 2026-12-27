# Knjigoteka

A chain of branches that sells books and lends them. Customers use a mobile app and staff use a Windows app.

The backend is ASP.NET Core on .NET 10 with EF Core, Postgres, RabbitMQ and Stripe (test mode). The apps are written in Flutter.

The project is being rebuilt piece by piece (see the [spec](https://github.com/AmerPupo/Knjigoteka/issues/1)). The two apps in `Knjigoteka.UI` are the old ones. They no longer work with this backend and will be replaced.

## Start the backend

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/).

1. Copy `.env.example` to `.env` and fill in the empty values.
   - `POSTGRES_PASSWORD`, `RABBITMQ_USERNAME` and `RABBITMQ_PASSWORD`: choose any. Use letters and numbers.
   - `Jwt__Key`: any text of at least 32 characters.
   - `SMTP_USERNAME` and `SMTP_PASSWORD`: only needed for emails to be sent.
   - `Stripe__SecretKey` and `Stripe__PublishableKey`: only needed for card payments.
2. Run:

   ```bash
   docker compose up --build
   ```

3. The API is at http://localhost:7031, and http://localhost:7031/swagger lists everything it can do.

The first start creates the database and fills it with sample data.

To start again from an empty database, run `docker compose down -v` and then step 2. This deletes everything you have added. You have to do this once if your database was created before the names in the code changed.

## Run the tests

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and Docker must be running.

```bash
dotnet test
```

The tests start their own temporary Postgres and remove it afterwards. They don't touch your data and don't need `.env`. GitHub runs them on every pull request.

## Apps

To run the old apps you need Flutter. Copy `Knjigoteka.UI/knjigoteka_mobile/.env.example` to `.env` in the same folder and fill it in.

In `Knjigoteka.UI/knjigoteka_desktop`:

```bash
flutter run -d windows
```

In `Knjigoteka.UI/knjigoteka_mobile`, with an Android emulator running:

```bash
flutter run
```

## Test accounts

| Role | Email | Password | App |
|---|---|---|---|
| Admin | admin@knjigoteka.local | Admin123! | desktop |
| Employee | employee@knjigoteka.local | Employee123! | desktop |
| Customer | ana@knjigoteka.local | Ana123! | mobile |

## Stripe test card

`4242 4242 4242 4242`, with any future date and CVC.

Started as a course project for Software Development II at the Faculty of Information Technologies, Mostar.
