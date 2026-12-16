# ParkingRealm - Bruno collection

API-kald der demonstrerer funktionaliteten ud fra usecases i `openspec/specs`. Åbn mappen `bruno/ParkingRealm` i Bruno (*Open Collection*) og vælg miljøet **Local**.

## Forudsætninger

1. API'et kører: `cd ParkingRealm; dotnet run --launch-profile http` (`http://localhost:5198`).
2. Registreringsnummer-mocken kører: `dotnet run --project ParkingRealm.RegistryMock`.
3. Development-databasen har de 20 eksempelpladser (oprettes ved opstart).
4. Administratorkonto: kør `00 Opsætning / Opret administratorkonto`, og tildel derefter rollen fra `ParkingRealm/`:
   `dotnet run --no-launch-profile -- --grant-admin admin@parkingrealm.local`
   Email og adgangskode kan ændres i miljøet `Local`.

## Kørsel

Kør hele collectionen med *Run* (rækkefølgen er fra mappe 00 til 09), eller enkeltkald for sig. Hvert kald har `assert`/`tests` og en `docs`-fane med den usecase, det demonstrerer.

| Mappe | Usecase-spec |
| --- | --- |
| 01 Registrering | user-registration |
| 02 Login | user-login |
| 03 Parkeringsoversigt | parking-availability |
| 04 Køretøjer | booking-prerequisites |
| 05 Booking | parking-reservations, booking-criteria |
| 06 Adgangskontrol | user-administration, booking-statistics (403) |
| 07 Logout | user-logout |
| 08 Glemt adgangskode | adgangskode-nulstilling |
| 09 Administrator | user-administration, booking-statistics |

## Bemærkninger

- Testdata (email, tidsrum) genereres i `collection.bru` hver gang `Registrer bruger` sendes, så collectionen kan køres igen. Variabler som `csrfToken`, `vehicleId` og `spaceId` sættes af post-response-scripts, så kør kaldene i rækkefølge.
- Bruno gemmer login- og antiforgery-cookies. CSRF-tokenet er bundet til brugeren og hentes derfor igen efter hvert login (`Hent CSRF-token`).
- Mislykkede logins tælles pr. IP (grænse 10 pr. 15 min). Mange kørsler i træk kan give `429` på login; vent eller start API'et igen.
- Nulstilling med et gyldigt link kræver token fra serverloggen (simuleret email), så det kan ikke automatiseres her.
