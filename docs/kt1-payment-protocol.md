# SEP KT1 kartično plaćanje — odobreni protokol

Ovaj dokument beleži dogovoreni protokol pre implementacije. Trenutni razvojni blok
(Checkpoint 4A) pokriva Parking katalog i kreiranje `PendingPayment` naloga; PSP i
bankarska forma dolaze u kasnijim blokovima.

## Dogovorene odluke

- Projekat je KT1 za jednočlani tim. QR, produženja, obaveštenja i ostale KO
  funkcionalnosti nisu deo KT1.
- Parking, PSP i banka su odvojeni servisi. `MERCHANT_ID` kojim Parking
  identifikuje trgovca kod PSP-a različit je od identiteta PSP-a/trgovca koji PSP
  koristi prema banci.
- Za jedan `ParkingOrder` postoji najviše jedna PSP transakcija i jedna bankarska
  forma. Posle definitivnog odbijanja novi pokušaj zahteva nov nalog i nove
  identifikatore. Timeout ili nepoznat ishod ne pokreće novu naplatu automatski.
- Banka kreira `BankPayment` pri inicijalizaciji forme. Obrada kartice menja taj
  zapis i rezerviše sredstva; ne pravi drugu bankarsku transakciju.
- `PAYMENT_ID`, PSP transaction ID i `GLOBAL_TRANSACTION_ID` su odvojeni
  identifikatori sa odvojenim vlasnicima. `ParkingOrder.Id` se ne koristi kao
  zamena za njih.
- RSD iznosi koriste 100 najmanjih jedinica po dinaru. Nalog čuva zaključan
  iznos u minor units i valutu koju je server obračunao.
- Za početni katalog Checkpointa 4A privremeno je izabrana linearna tarifa po
  minuti: `PricePerMinuteMinor * DurationMinutes`. Primer Centar tarife je
  500 minor units/minut, pa je 60 minuta 30.000 minor units = 300 RSD. Ovo je
  demonstraciona formula koju treba potvrditi ako specifikacija ili predmet
  zahteva tarifiranje po vremenskim blokovima.
- Bankarska forma važi najviše 10 minuta i ne duže od roka plaćanja naloga.
  Banka određuje `ACQUIRER_TIMESTAMP` kao stvarno vreme uspešne rezervacije.
- Banka ne čuva niti loguje PAN/CVV/CVC. Sintetički kartični podaci se mapiraju
  interno na postojeći `CardToken` mehanizam.
- Bankarska potvrda ide autentifikovanim servisnim pozivom; korisnički redirect
  nije dokaz plaćanja. Timeout/prekid veze ostavlja ishod nepoznatim, ne `Failed`.
- Parking ažurira nalog i, kada je plaćanje blagovremeno, kreira sesiju u jednoj
  SQL transakciji. `Paid` je međustanje unutar te transakcije; uspešna obrada se
  komituje kao `Applied` zajedno sa tačno jednom sesijom. Kašnjenje potvrde posle
  roka vodi u `RefundPending`, bez aktivacije.
- Ne uvode se novi servisi, broker, CQRS, MediatR niti nepotrebna infrastruktura.

## Planirani uspešan tok

```mermaid
sequenceDiagram
    autonumber
    actor U as Korisnik
    participant P as Parking.API
    participant PD as Parking baza
    participant S as PSP.API
    participant SD as PSP baza
    participant B as Bank.API
    participant BD as Bank baza

    U->>P: Prijavljen korisnik bira vozilo, zonu, tarifu i trajanje
    P->>PD: Proveri vlasništvo, aktivnu zonu/tarifu i pravila trajanja
    P->>P: Izračunaj cenu iz tarife; ne prihvataj cenu od klijenta
    P->>PD: Sačuvaj ParkingOrder (PendingPayment, zaključan iznos/valuta)
    PD-->>P: ParkingOrder.Id
    P-->>U: Nalog i iznos za plaćanje

    Note over P,B: Sledeći koraci pripadaju kasnijim KT1 implementacionim blokovima
    P->>S: Autentifikovana inicijalizacija (Parking MERCHANT_ID, MERCHANT_ORDER_ID, AMOUNT, CURRENCY, timestamp)
    S->>SD: Sačuvaj PSP transakciju i idempotency ključ
    S->>B: Autentifikovan zahtev (bankarski MERCHANT_ID, STAN, PSP_TIMESTAMP, AMOUNT, CURRENCY)
    B->>BD: Kreiraj PAYMENT_ID i vremenski ograničenu formu
    B-->>S: PAYMENT_ID, PAYMENT_URL, iznos/valuta i istek
    S->>SD: Sačuvaj bankarski identifikator
    S-->>P: PSP transaction ID i PAYMENT_URL
    P-->>U: Redirect na PAYMENT_URL
    U->>B: Predaje kartičnu formu jednom
    B->>B: Validira PAN/Luhn, ime, SECURITY_CODE i MM/YY
    B->>BD: Proveri karticu/sredstva i rezerviši iznos transakciono
    BD-->>B: Rezervacija uspešna
    B->>BD: Sačuvaj konačan status, GLOBAL_TRANSACTION_ID i ACQUIRER_TIMESTAMP
    B-->>S: Autentifikovana konačna potvrda
    S->>SD: Trajno evidentiraj rezultat
    S->>P: Autentifikovana potvrda sa ACQUIRER_TIMESTAMP
    P->>PD: Jedna transakcija: MarkPaid, napravi sesiju, MarkApplied
    PD-->>P: Nalog Applied i tačno jedna sesija
    P-->>S: Potvrda prijema
    S-->>B: Potvrda prijema
    B-->>U: Rezultat/redirect; redirect nije osnova za aktivaciju
```

## Identifikatori

| Identifikator | Vlasnik | Značenje |
|---|---|---|
| `ParkingOrder.Id` | Parking | Nalog sa zaključanom cenom i jedini KT1 pokušaj tog naloga |
| Parking `MERCHANT_ID` | Parking/PSP konfiguracija | Identitet Parking trgovca kod PSP-a |
| `MERCHANT_ORDER_ID` | Parking | Referenca trgovčevog naloga koju PSP čuva; format/mapiranje na `ParkingOrder.Id` mora biti eksplicitno |
| PSP transaction ID | PSP | Identitet PSP transakcije za taj Parking nalog |
| bankarski `MERCHANT_ID` | PSP/Banka konfiguracija | Identitet PSP trgovca/autorizovanog klijenta kod banke; nije Parking `MERCHANT_ID` |
| `STAN` | PSP | Bankarski trag zahteva; koristi se zajedno sa dogovorenim vremenom/opsegom, nije PSP transaction ID |
| `PAYMENT_ID` | Banka | Identitet jedne inicijalizovane bankarske forme/transakcije |
| `GLOBAL_TRANSACTION_ID` | Banka | Referenca konačne bankarske operacije |

## Statusna i greška pravila

- Parking nalog počinje kao `PendingPayment`. Autoritativna blagovremena potvrda
  vodi kroz `Paid` do `Applied` u jednoj transakciji. Definitivno odbijanje je
  `Failed`; istek bez potvrđene naplate je `Expired`; zakašnjela naplata je
  `RefundPending`.
- Timeout, HTTP 500 ili nedostupan servis ne znače `Failed`. Isti mrežni zahtev
  se ponavlja idempotentno sa istim ključem/identifikatorima; nov pokušaj se ne
  pravi dok ishod nije razrešen.
- Banka rezerviše sredstva i sačuva rezultat pre obaveštenja PSP-u. Ako odgovor
  ne stigne, PSP proverava status bankarskog plaćanja postojećim ID-jem, ne
  inicijalizuje novo.
- PSP trajno sačuva bankarski rezultat pre callback-a Parking-u. Ako Parking nije
  dostupan, ponavlja se isti autentifikovani callback; korisnički redirect nije
  zamena za njega.
- Ponovljena inicijalizacija/form submission sa istim ID-jem vraća postojeći
  rezultat. Dve istovremene predaje ne smeju izvršiti dvostruku rezervaciju.

## Otvorene odluke pre odgovarajuće implementacije

- Potvrditi da demonstraciono linearno tarifiranje i opsezi trajanja odgovaraju
  očekivanjima predmeta; trenutne vrednosti su početna sintetička konfiguracija.
- Tačno trajanje `ParkingOrder` roka je podesivo; trenutno je početna vrednost
  10 minuta kako bi forma mogla da istekne najkasnije sa nalogom.
- Tačan payload/potpis callback-a, retry interval i operativni način usaglašavanja
  kada status ostane nepoznat.
- Sintetički PAN/ime/CVV testni skup i tačna pravila provere imena i formata.
- Da li parking frontend u ovoj fazi postoji; trenutni obim obezbeđuje API i
  Identity tok, ne korisnički UI.

## Checkpoint 4D-A — PSP → Bank integracija

Ovaj blok povezuje postojeći PSP checkout sa postojećom bankarskom formom, bez
Parking callback-a i bez aktiviranja ParkingSession.

- Korisnik prvo otvara PSP checkout, a dugme šalje antiforgery-zaštićen POST na
  isti `/checkout/{checkoutToken}` URL. Browser šalje samo antiforgery token;
  iznos, valuta, bankarski `MERCHANT_ID`, `STAN` i vremena uzimaju se iz PSP
  konfiguracije i sačuvanog `PspPayment` zapisa.
- PSP poziva `POST /api/bank/payments/initialize` sa `X-Bank-Api-Key`, bankarskim
  `MERCHANT_ID`, PSP transaction ID-jem, stabilnim `STAN`/`PSP_TIMESTAMP`,
  zaključanim `AmountMinor`/`Currency` i rokom PSP transakcije.
- PSP prvo upisuje stabilne podatke za bankarski zahtev. `RowVersion` rešava
  konkurentno upisivanje; `Bank.API` koristi jedinstvenost po PSP transaction
  ID-ju i fingerprint zahteva. Nijedan SQL transaction nije otvoren tokom HTTP
  poziva.
- `PAYMENT_ID` se čuva uz PSP zapis. Tokenizovani `PAYMENT_URL` koristi se samo
  za redirect i ne čuva se ni u bazi ni u logovima. Ponovljeni zahtev šalje
  identičan bankarski payload, pa Bank.API vraća isti form URL.
- Timeout, HTTP 5xx ili neispravan odgovor ne znače neuspešno plaćanje. PSP
  beleži `Unknown` ili `TemporarilyUnavailable` i ponavlja samo istu inicijalnu
  poruku sa istim PSP transaction ID-jem, STAN-om, timestamp-om, iznosom,
  valutom i rokom. HTTP 409 od banke takođe ostaje nerešen konflikt.
- Merchant `GET /api/psp/transactions/{pspTransactionId}` autentifikovano čita
  `GET /api/bank/payments/{paymentId}` i sinhronizuje samo bankarski odgovor koji
  se poklapa po PAYMENT_ID, PSP transaction ID-ju, iznosu i valuti. `Reserved`
  mora imati GUID `GLOBAL_TRANSACTION_ID` i `ACQUIRER_TIMESTAMP`; sentinel
  `!LEGACY!` se odbacuje. Browser redirect nikada nije potvrda rezervacije.
- `PspPaymentStatus` sada čuva `Pending`, `Expired`, `Reserved` ili `Declined`;
  odvojeni `BankInitializationStatus` razlikuje `InProgress`, `Unknown`,
  `TemporarilyUnavailable`, `Initialized` i definitivno odbijenu
  inicijalizaciju. Bankarska forma ostaje odgovorna za `AwaitingCardEntry`,
  `Reserved` i `Declined`.
- PSP šema se proširuje migracijom `AddBankPaymentIntegration`. Integracija
  koristi `BankIntegration:BaseUrl`, `MerchantId` i `TimeoutSeconds` iz
  konfiguracije, a `BankIntegration:ApiKey` iz User Secrets ili environment
  promenljive. Nije dodat PSP → Parking callback, refundacija ni aktivacija
  parking sesije.
