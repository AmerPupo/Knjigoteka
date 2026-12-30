# Knjigoteka

A chain of branches that sells books and lends them. Customers use a mobile app and staff use a Windows app.

The backend is ASP.NET Core on .NET 10 with EF Core, Postgres, QStash and Stripe (test mode). The apps are written in Flutter.

The project is being rebuilt piece by piece (see the [spec](https://github.com/AmerPupo/Knjigoteka/issues/1)). The two apps in `Knjigoteka.UI` are the old ones. They no longer work with this backend and will be replaced.

## Start the backend

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/).

1. Copy `.env.example` to `.env` and fill in the empty values.
   - `POSTGRES_PASSWORD`: choose any. Use letters and numbers.
   - `Admin__Email` and `Admin__Password`: your own admin login. Keep it private. The password needs at least 8 characters, with upper and lower case, a number and a symbol (not `$`, `#` or quotes).
   - `Jwt__Key`: any text of at least 32 characters.
   - `SMTP_USERNAME` and `SMTP_PASSWORD`: only needed for emails to be sent. For Gmail the password is an [app password](https://myaccount.google.com/apppasswords), not your own.
   - `Stripe__SecretKey`, `Stripe__PublishableKey` and `Stripe__WebhookSecret`: only needed for card payments (see below).
2. Run:

   ```bash
   docker compose up --build
   ```

3. The API is at http://localhost:7031, and http://localhost:7031/swagger lists everything it can do.

The first start creates the database and your admin. Changing the two admin settings later doesn't change that account.

## Emails

The API doesn't send email itself. It gives a message to the queue, [QStash](https://upstash.com/docs/qstash), which calls the email service in `Knjigoteka.EmailService`. Only calls signed by the queue are acted on. If the service fails or is down, QStash tries 3 more times over about half an hour, then keeps the message in its dead letter queue, where it can be sent again by hand, for 3 days on the free plan. The alert is already removed by then, so a message nobody resends is lost. A message delivered twice sends one email.

Locally, `docker compose` runs Upstash's development queue, so no Upstash account is needed. Demo accounts are never emailed.

## Card payments

Only Stripe's [test mode](https://docs.stripe.com/test-mode) works: the API refuses to start with a live key.

An order counts as paid only when Stripe itself tells the API, at `/api/Stripe/webhook`. Stripe can't reach your PC on its own, so while developing run the [Stripe CLI](https://docs.stripe.com/stripe-cli) next to the API, and put the `whsec_...` it prints into `Stripe__WebhookSecret`:

```bash
stripe listen --events payment_intent.succeeded --forward-to localhost:7031/api/Stripe/webhook
```

Online, add a webhook endpoint in Stripe for `https://<your API>/api/Stripe/webhook` with the event `payment_intent.succeeded`, and use its signing secret.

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

## Put it online

The online API is the same `Dockerfile`, run by Vercel, with its data in Postgres on Neon. The email service is a second Vercel project, built from `Knjigoteka.EmailService`.

**To deploy a new version, merge into `main`.** Vercel builds the image and switches to it.

### Set up once

1. In [Neon](https://neon.com), create a project with Postgres 17 or 18 in Frankfurt (`eu-central-1`). In its SQL editor run:

   ```sql
   CREATE DATABASE knjigoteka LOCALE_PROVIDER icu ICU_LOCALE 'en-US' TEMPLATE template0;
   ```

   The database Neon makes by itself sorts Č, Š and Ž after Z.

2. From Neon's connection details, write the connection string in this form. Use the **direct** host, without `-pooler` in its name:

   ```
   Host=...;Database=knjigoteka;Username=...;Password=...;SSL Mode=VerifyFull
   ```

3. Fill the database from your PC. Put these lines in a file called `neon.env`, without quotes:

   ```
   ConnectionStrings__DefaultConnection=Host=...
   Admin__Email=...
   Admin__Password=...
   ```

   Run this, then **delete `neon.env`**. On a new database one `fail:` line about `__EFMigrationsHistory` is expected. Running it again later **deletes everything** online and starts from the sample data.

   ```bash
   docker build -t knjigoteka-api .
   docker run --rm --env-file neon.env knjigoteka-api reset-data
   ```

4. In [Vercel](https://vercel.com), import this repository (it should pick the **Container** preset). In Settings → Environment Variables add these for **Production only**, so that a branch that isn't merged can never reach the real database. Then redeploy.

   | Name | Value |
   |---|---|
   | `ConnectionStrings__DefaultConnection` | the connection string from step 2 |
   | `Jwt__Key` | a new random text of at least 32 characters, not the one in your `.env` |
   | `Admin__Email`, `Admin__Password` | your admin login, as in step 3 |
   | `PORT` | `8080` |
   | `Stripe__SecretKey`, `Stripe__WebhookSecret` | your Stripe **test** key and the online webhook's signing secret |

`vercel.json` puts the API in Frankfurt, next to the database.

### Set up emails

1. In [Upstash](https://console.upstash.com/qstash) (free, no card), pick the EU region and copy `QSTASH_URL`, `QSTASH_TOKEN`, `QSTASH_CURRENT_SIGNING_KEY` and `QSTASH_NEXT_SIGNING_KEY`.
2. Make a Gmail [app password](https://myaccount.google.com/apppasswords) for the address emails come from.
3. In Vercel, import this repository **a second time** as a new project, with **Root Directory** `Knjigoteka.EmailService`. This needs the folder to be on `main`. In the new project's **Settings → Build and Deployment**, set **Framework Preset** to **Container**: left as it is, Vercel only publishes the folder's files and nothing runs. Add these for **Production only**, then redeploy:

   | Name | Value |
   |---|---|
   | `EMAIL_SERVICE_URL` | `https://<this project's address>/emails` |
   | `QSTASH_CURRENT_SIGNING_KEY`, `QSTASH_NEXT_SIGNING_KEY` | from step 1 |
   | `ConnectionStrings__DefaultConnection` | the same as the API's |
   | `SMTP_HOST`, `SMTP_PORT` | `smtp.gmail.com`, `587` |
   | `SMTP_USERNAME`, `SMTP_PASSWORD` | the Gmail address and its app password |
   | `PORT` | `8080` |

4. In the API's project add `QSTASH_URL`, `QSTASH_TOKEN` and `EMAIL_SERVICE_URL` (exactly the same address as in step 3), then redeploy.

What doesn't work online yet:

- No hourly job yet ([#17](https://github.com/AmerPupo/Knjigoteka/issues/17)). Reservations still expire on time: a hold older than 48 hours is released as soon as anyone looks at reservations, penalty points or branch stock, or lends a copy. A card order not paid within an hour is likewise cancelled as soon as anyone looks at orders, adds to a cart, checks out, or requests or approves a restock.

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
