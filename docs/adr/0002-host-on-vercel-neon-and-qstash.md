# Host on Vercel, Neon and QStash instead of SQL Server and RabbitMQ

Hosting has to be free. Vercel can run the C# API and the email service as containers, but they sleep when idle, so nothing can sit waiting on a RabbitMQ queue and SQL Server has nowhere to run. We use Postgres on Neon for data, and QStash as the queue: it calls the email service over HTTP for each message, retries failures, and triggers timed jobs.

## Considered Options

- **Azure for Students**: would have kept SQL Server; rejected in favour of a Vercel-style platform.
- **Cloudflare Containers**: usage is only included in the paid Workers plan.

## Consequences

- Vercel's container support is in beta. The API stays a standard Docker image so it can move to another host.
- The first request after an idle period is slow.
- Timed work, such as expiring reservations, cannot be a loop inside the API. It has to be an endpoint that QStash calls.
