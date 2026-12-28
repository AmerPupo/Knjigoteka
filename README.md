# Knjigoteka

A chain of branches that sells books and lends them. Customers use a mobile app and staff use a Windows app.

The backend is ASP.NET Core on .NET 10 with EF Core, Postgres, RabbitMQ and Stripe (test mode). The apps are written in Flutter.

The project is being rebuilt piece by piece (see the [spec](https://github.com/AmerPupo/Knjigoteka/issues/1)). The two apps in `Knjigoteka.UI` are the old ones. They no longer work with this backend and will be replaced.

## Start the backend

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/).

1. Copy `.env.example` to `.env` and fill in the empty values.
   - `POSTGRES_PASSWORD`, `RABBITMQ_USERNAME` and `RABBITMQ_PASSWORD`: choose any. Use letters and numbers.
   - `Admin__Email` and `Admin__Password`: your own admin login. Keep it private. The password needs at least 8 characters, with upper and lower case, a number and a symbol (not `$`, `#` or quotes).
   - `Jwt__Key`: any text of at least 32 characters.
   - `SMTP_USERNAME` and `SMTP_PASSWORD`: only needed for emails to be sent.
   - `Stripe__SecretKey` and `Stripe__PublishableKey`: only needed for card payments.
2. Run:

   ```bash
   docker compose up --build
   ```

3. The API is at http://localhost:7031, and http://localhost:7031/swagger lists everything it can do.

The first start creates the database and your admin. Changing the two admin settings later doesn't change that account.

## Sample data

```bash
docker compose run --build --rm knjigoteka-api reset-data
```

This **deletes everything in the database**, including registered accounts, and fills it with sample data. Run it as often as you like. The admin is created again from your settings.

**If your database is from before the private admin**, it still accepts the old passwords that are public in this repository's history. Run the command above once. If it was created before the names in the code changed, first run `docker compose down -v`, which deletes it.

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

## Demo accounts

The sample data includes these two. Their email and password can't be changed.

| Role | Email | Password | App |
|---|---|---|---|
| Employee | demo.employee@knjigoteka.local | DemoEmployee1! | desktop |
| Customer | demo.customer@knjigoteka.local | DemoCustomer1! | mobile |

## Stripe test card

`4242 4242 4242 4242`, with any future date and CVC.

Started as a course project for Software Development II at the Faculty of Information Technologies, Mostar.
