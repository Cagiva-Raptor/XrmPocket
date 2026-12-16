# Plugin Registration in XrmPocket: wat een agent kan

Dit document beschrijft wat een agent (bijvoorbeeld een andere OpenCode-sessie) kan doen via de Plugin Registration-tab (PRT) in XrmPocket.

## Huidige status

- **Lezen:** registraties (assemblies, plug-in types, berichten, entiteiten, fases, modi, rangen en status) via SQL.
- **Schrijven:** alleen via **voorstellen**. Een agent dient een voorstel in, en een mens keurt het goed of wijst het af. Er wordt niets geschreven voordat een mens goedkeurt.

## Wat een agent kan

| Actie | Kan? | Hoe |
|---|---|---|
| Registraties lezen | Ja | SQL-query via `POST /api/query` |
| Registraties filteren | Ja | `WHERE` in de SQL, of client-side in de tab |
| Schrijfacties in Dataverse | Alleen via voorstel | `POST /api/prt/proposals`, daarna goedkeuring door een mens |
| Direct schrijven (`/api/prt/steps/*`) | Nee | Vereist recht `prt-approve` |
| Goedkeuren of afwijzen | Nee | Vereist recht `prt-approve` |

## Toegang

- Een XrmPocket-account met het recht **`sql-read`** om te lezen, en **`prt`** om voorstellen in te dienen.
- Het recht **`prt-approve`** is voor de mens die goedkeurt. Een agent krijgt dit recht niet.
- Inloggen: `POST /api/login` met `username` en `password`. Het account krijgt een sessiecookie.
- Gebruik **geen** beheerdersaccount voor een agent. Maak een apart account aan via **Globale instellingen → Gebruikers**.

## Voorbeeldquery

```sql
SELECT step.name, step.stage, step.mode, step.statecode,
       assembly.name AS assemblyname, plugintype.typename AS plugintypename,
       sdkmessage.name AS messagename, filter.primaryobjecttypecode AS entityname
FROM sdkmessageprocessingstep step
LEFT OUTER JOIN plugintype ON plugintype.plugintypeid = step.plugintypeid
LEFT OUTER JOIN pluginassembly assembly ON assembly.pluginassemblyid = plugintype.pluginassemblyid
LEFT OUTER JOIN sdkmessage ON sdkmessage.sdkmessageid = step.sdkmessageid
LEFT OUTER JOIN sdkmessagefilter filter ON filter.sdkmessagefilterid = step.sdkmessagefilterid
ORDER BY assembly.name, plugintype.typename, step.rank
```

Verzend de query via `POST /api/query` met `{ "connectionId": "...", "sql": "...", "maxRows": 1000 }`. Het antwoord bevat `resultSets[0].columns` en `resultSets[0].rows`.

## Codes

- **Fase (`stage`):** `10` pre-validatie, `20` pre-operatie, `40` post-operatie.
- **Modus (`mode`):** `0` synchroon, `1` asynchroon.
- **Status (`statecode`):** `0` actief, `1` inactief.

## Goedkeuringsflow (schrijven via voorstellen)

1. **Voorstel indienen** (recht `prt`): `POST /api/prt/proposals` met `connectionId`, `title`, `description`, `actions` (maximaal 50) en optioneel `dependsOn`. De server valideert alles en zet een leesbaar plan klaar. Er wordt niets geschreven.
2. **Beoordelen:** in de tab **Plugin Registration** staat onder *Voorstellen van agents* het plan, de beschrijving en wie het indiende. Het bel-icoon in de werkbalk toont het aantal wachtende voorstellen. Onder *Alle voorstellen* zoek en filter je op datum, status en tekst, en klap je een voorstel open om te zien wat er veranderde.
3. **Goedkeuren of afwijzen** (recht `prt-approve`): bij goedkeuring voert XrmPocket de acties in volgorde uit. Bij een fout stopt het en wordt de reden vastgelegd. Voor PRD is een extra bevestiging nodig. Voorstellen met `solution-import` of `envvar-set` vragen extra bevestiging.
4. **Logboek:** elke actie komt in `~\.config\xrmpocket\prt-audit.jsonl`. Voorstellen staan in `~\.config\xrmpocket\prt-proposals\`.

### Acties in een voorstel

| Type | Doel |
|---|---|
| `state` | Een step activeren of deactiveren |
| `delete` / `create` | Een step verwijderen of aanmaken |
| `solution-add-assembly` / `solution-remove-component` | Een component toevoegen of verwijderen in een solution |
| `solution-version` / `solution-export` | Een solution-versie zetten of een solution exporteren |
| `assembly-update` | Een assembly in-place bijwerken (alleen build/revisie; major/minor is een nieuwe assembly) |
| `solution-import` | Een managed solution importeren |
| `envvar-set` | Een omgevingsvariabele instellen. De waarde gaat via de popup of vooraf in het voorstel, en is verborgen |
| `step-configure` | Het unsecure pad en de secure configuratie (naam van de env var) van een step zetten |

### Afhankelijkheden tussen voorstellen (`dependsOn`)

Een voorstel kan wachten op eerdere voorstellen. Geef in `dependsOn` de **ID** mee (de lange code uit de aanmaakrespons, niet het nummer) van de voorstellen die eerst moeten slagen.

- Bij indienen wordt elke ID gecontroleerd. Een onbekende ID wordt geweigerd.
- Het plan krijgt de regel `Vereist: voorstel #N moet eerst uitgevoerd zijn`.
- Goedkeuren kan pas als alle afhankelijkheden de status **executed** hebben. Anders weigert de server met de naam en status van het wachtende voorstel. Afwijzen kan altijd.
- Mislukte of afgewezen afhankelijkheden blokkeren het vervolg. Dan moet er een nieuw voorstel komen.

Voorbeeld: een DEV-export gevolgd door een ACC-import.

```json
{
  "connectionId": "<ACC>",
  "title": "ACC: import SavacoCustomPlugins",
  "dependsOn": ["<id van het DEV-exportvoorstel>"],
  "actions": [{ "type": "solution-import", "solutionUniqueName": "SavacoCustomPlugins", "fileBase64": "..." }]
}
```

## Vaste volgorde voor een solution-deployment

Bij een import van een managed solution met plugin-steps moet de step-configuratie in dezelfde goedkeuringsflow zitten, niet als losse stap erna.

1. `solution-import` (managed-zip)
2. `envvar-set` voor elke omgevingsvariabele uit de zip (waarde via popup bij goedkeuren)
3. `step-configure` voor elke plugin-step die een pad of secure configuratie nodig heeft. Het pad moet met `/` beginnen. De secure configuratie is de naam van de env var, niet het geheim zelf.

Reden: een eerdere import in ACC zette de unsecure en secure configuratie van de steps niet. Daardoor faalde de plugin met "Unsecure configuratie (pad) ontbreekt".

## Grenzen

- Schrijven gaat alleen via goedgekeurde voorstellen. Een agent heeft geen directe schrijfrechten.
- Kies de juiste omgeving (SAV-DEV, SAV-TEST, SAV-ACC of SAV-PRD) via `connectionId`.
- Schrijven naar SAV-PRD alleen na expliciet verzoek en extra bevestiging.
- Het wachtwoord van een agent staat niet in de documentatie of in de chat.
