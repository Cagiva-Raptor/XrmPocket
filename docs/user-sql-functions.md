# Eigen SQL-functies

XrmPocket ondersteunt twee soorten eigen functies.

## 1. SQL-expressie

Een SQL-functie wordt vóór uitvoering als macro uitgebreid. Ze werkt in `SELECT`, `UPDATE`, `INSERT`, `SET`, `IF`, `WHILE` en cursors.

```text
Naam: STRPSYM
Taal: SQL-expressie
Parameters: value
Body: REPLACE(REPLACE(REPLACE(REPLACE(value, ' ', ''), '.', ''), '-', ''), '/', '')
```

```sql
SET @clean = STRPSYM(@enterpriseNumber);
```

## 2. JavaScript

JavaScript geeft meer vrijheid dan SQL. De body is een echte server-side JavaScript-functiebody.

```text
Naam: JS_CLEAN
Taal: JavaScript
Parameters: value
Body:
return String(value ?? '')
  .replace(/[^A-Za-z0-9]/g, '')
  .toUpperCase();
```

```sql
SELECT name, JS_CLEAN(name) AS cleaned
FROM account;

UPDATE account
SET ondernemingsnummer = JS_CLEAN(ondernemingsnummer)
WHERE accountid = '00000000-0000-0000-0000-000000000000';
```

JavaScript werkt ook in variabelen en WHILE-loops:

```sql
WHILE @index < 10
BEGIN
  SET @value = JS_CLEAN(@value);
  SET @index = @index + 1;
END;
```

Parameters worden in dezelfde volgorde doorgegeven:

```text
Naam: JOIN3
Parameters: value, left, right
Body: return String(left) + ':' + String(value) + ':' + String(right);
```

```sql
SELECT JOIN3('middle', 'left', 'right'); -- left:middle:right
```

## Beperkingen en veiligheid

- Maximaal 8 parameters.
- Eén JavaScript-uitvoering krijgt maximaal 2 seconden en 10.000 statements.
- De JavaScript-runtime heeft geen browser-DOM, geen jQuery en geen netwerk-/bestandstoegang. jQuery is een DOM-bibliotheek en is niet geschikt voor dataproc​essing.
- JavaScript-resultaten moeten string of `null` zijn in de eerste versie.
- De body wordt syntactisch gevalideerd bij opslaan.
- Recursie is beperkt tot 16 uitbreidingen voor SQL-macro's.
- De bestaande SQL safety-check blijft actief na uitbreiding.
- Als JavaScript-functies aanwezig zijn, schakelt die query de TDS-endpoint uit en gebruikt SQL 4 CDS de lokale expression-engine. De normale TDS-route blijft voor queries zonder JavaScript-functies.

## Opslag

Functies staan lokaal in `~/.config/xrmpocket/functions.json` en worden beheerd via **Instellingen > Eigen SQL-functies**.

## Test op SAV-TEST

Getest op 2026-11-30:

- `JS_CLEAN('hello-js')` → `HELLOJS`
- 3 iteraties in `WHILE` → `SAVTEST42`
- 3 parameters → `left:middle:right`
- 5 accountnamen via `JS_CLEAN(name)` → correcte transformatie
- UPDATE met niet-bestaande GUID → 0 records gewijzigd
