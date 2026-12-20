# BerberRandevu

An end-to-end appointment booking system for a barber shop: customers book without an account, barbers manage their day from a panel.

> 🚧 Work in progress. Built step by step; see the roadmap below.

## Tech stack

- **Backend:** ASP.NET Core (.NET 10), EF Core, PostgreSQL
- **Frontend:** React + TypeScript (Vite)
- **Testing:** xUnit, Testcontainers (real PostgreSQL in tests), Playwright
- **CI:** GitHub Actions

## Running locally

Requirements: .NET 10 SDK, Docker.

```bash
# start the development database
docker compose up -d db

# run the API
dotnet run --project src/Berber.Api

# run all tests (needs Docker running)
dotnet test
```

## Roadmap

- [x] Project skeleton, health endpoint, CI
- [ ] Data model with database-level double-booking protection
- [ ] Slot calculation engine
- [ ] Public booking API (no account needed)
- [ ] Cancel / reschedule via secure link
- [ ] Panel auth, roles and barber invites
- [ ] Panel API: calendar, settings, stats
- [ ] Notifications (email, SMS-ready), reminders
- [ ] React frontend: booking, manage page, panel
- [ ] Demo mode, Docker image, end-to-end tests

---

### Türkçe özet

Bir berber dükkânı için uçtan uca randevu sistemi. Müşteriler hesap açmadan randevu alır, iptal eder veya saatini değiştirir. Berberler randevularını panelden yönetir.
