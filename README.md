# Knjigoteka

Informacioni sistem za knjižare i biblioteke: kupovina, rezervacija i posudba knjiga te recenzije.
Sastoji se od desktop i mobilne aplikacije (Flutter) i backenda (ASP.NET Core, EF Core, SQL Server, RabbitMQ, Stripe).

## Pokretanje

### Konfiguracija

Kopirati svaki `.env.example` u `.env` u istom folderu i popuniti prazne vrijednosti:

- `.env.example` (root)
- `ReservationEmailConsumer/.env.example`
- `Knjigoteka.UI/knjigoteka_mobile/.env.example`

`Jwt__Key` mora imati najmanje 32 znaka.

### Backend

```bash
docker compose up --build
```

API je dostupan na portu 7031.

### Aplikacije

U folderu `Knjigoteka.UI/knjigoteka_desktop`:

```bash
flutter run -d windows
```

U folderu `Knjigoteka.UI/knjigoteka_mobile` (uz pokrenut Android emulator):

```bash
flutter run
```

## Testni nalozi

| Uloga | Email | Lozinka | Aplikacija |
|---|---|---|---|
| Administrator | admin@knjigoteka.local | Admin123! | desktop |
| Radnik | radnik@knjigoteka.local | Radnik123! | desktop |
| Korisnik | ana@knjigoteka.local | Ana123! | mobilna |

## Stripe testna kartica

`4242 4242 4242 4242`, bilo koji budući datum i CVC.

Projekat iz predmeta Razvoj softvera II, Fakultet informacijskih tehnologija Mostar.
