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

- Alle testdata (emails, adgangskoder, navne, registreringsnumre, tidspunkter, ugyldige værdier) ligger i miljøet `Local` og kan ændres der. Booking-tidsrum udledes af `bookingDaysAhead`, `bookingStartHour`, `bookingDurationHours` og `bookingDayJitter` (spredning over tilfældige dage, så gentagne kørsler ikke fylder de samme pladser; 0 giver faste dage). Variabler som `csrfToken`, `vehicleId` og `spaceId` sættes af post-response-scripts, så kør kaldene i rækkefølge.
- "Opret bruger" og redigér/slet-kaldene i mappe 09 bruger de samme `createdUser*`-data. Redigér/slet slår brugeren op via email (`Slå bruger op`), så hvert kald kan testes alene som administrator. "Ryd op - slet oprettet bruger" sletter brugeren til sidst, så collectionen kan køres igen. Slettes brugeren ikke (fx fordi en kørsel afbrydes), giver "Opret bruger"/"Registrer bruger" `400`, indtil brugeren er slettet.
- Bruno gemmer login- og antiforgery-cookies. CSRF-tokenet er bundet til brugeren og hentes derfor igen efter hvert login (`Hent CSRF-token`).
- Mislykkede logins tælles pr. IP (grænse 10 pr. 15 min), og API'et tillader kun 100 kald pr. minut pr. IP. En fuld kørsel bruger ca. 95 kald, så to kørsler lige efter hinanden giver `429`. Vent et minut, eller start API'et med `$env:RateLimiting__PermitLimit='1000'` (og evt. `$env:LoginSecurity__IpMaxFailedAttempts='1000'`).
- Nulstilling med et gyldigt link kræver token fra serverloggen (simuleret email), så det kan ikke automatiseres her.
