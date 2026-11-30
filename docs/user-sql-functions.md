# Eigen SQL-functies

Eigen functies zijn lokale SQL-expressiemacro's. Ze worden vóór de veiligheidscontrole en uitvoering door XrmPocket uitgebreid en werken daarom overal waar een scalar SQL-expressie is toegestaan:

- `SELECT`
- `UPDATE ... SET`
- `INSERT ... SELECT`
- `DECLARE`/`SET`
- `IF`/`WHILE`
- cursors
- geneste eigen functies

## Definitie

Een functie heeft:

- een naam met letters, cijfers en underscores;
- één of meer unieke parameternamen;
- een geldige SQL-expressie als body;
- optioneel een beschrijving.

Voorbeeld:

```text
Naam: STRPSYM
Parameters: value
Body: REPLACE(REPLACE(REPLACE(REPLACE(value, ' ', ''), '.', ''), '-', ''), '/', '')
```

Gebruik:

```sql
SET @clean = STRPSYM(@enterpriseNumber);

UPDATE account
SET ondernemingsnummer = STRPSYM(ondernemingsnummer)
WHERE accountid = '00000000-0000-0000-0000-000000000000';
```

## Opslag

Functies staan lokaal in `~/.config/xrmpocket/functions.json`. Ze worden beheerd via `Instellingen > Eigen SQL-functies`.

## Veiligheid

- De body wordt als SQL-expressie gevalideerd bij opslaan.
- De bestaande SQL safety-check wordt uitgevoerd na uitbreiding.
- Parametervervanging gebeurt via de T-SQL AST en verandert tekst in stringliterals niet.
- Onbekende functies blijven doorlopen naar SQL 4 CDS.
- Recursie is beperkt tot 16 uitbreidingen.
- Een fout argumentaantal geeft `function_error`.

## Test op SAV-ACC

Read-only test op beide `SAVACO NV`-accounts:

```text
SAVACONV
SAVACONV
```

Een UPDATE met `accountid` `00000000-0000-0000-0000-000000000000` werd uitgevoerd om de functie in een UPDATE-context te testen; 0 records werden gewijzigd.
