# XrmPocket: starten, bouwen en beheren

Deze handleiding beschrijft hoe de XrmPocket-server op de laptop draait, zodat je hem ook zonder de oorspronkelijke sessie kunt herstarten. Er staan geen wachtwoorden of sleutels in. Die staan in de map `secrets\` (niet in git).

## Overzicht

| Onderdeel | Poort / adres | Waar |
|---|---|---|
| XrmPocket API + web-UI | `4108`, alle interfaces | `backend\XrmPocket.Api` |
| LiteLLM-proxy (Copilot) | `127.0.0.1:4000` | `secrets\litellm-config.yaml`, geplande taak |
| Tailscale Serve (HTTPS naar proxy) | `https://laptop-savaco.tail3d6a66.ts.net:8443` | `tailscale serve` |
| Andere service op poort 3000 | niet van XrmPocket | niet aanraken |

Poorten 4101 t/m 4107 en 4116 horen niet bij XrmPocket. Laat ze met rust.

## Eenmalige voorbereiding

1. **Wachtwoord beheerder:** `secrets\wachtwoord.txt` bevat het wachtwoord van het account `admin`. Bij de eerste start wordt dat account aangemaakt in `~/.config/xrmpocket/users.json`. Daarna is dit bestand alleen nodig als je het account opnieuw wilt aanmaken.
2. **Dotnet:** de lokale SDK is 10.0. De projectinstelling staat op `net11.0`. Lokaal bouw je daarom altijd met `-p:TargetFramework=net10.0` (zie hieronder). Verander de `.csproj` niet voor lokaal gebruik.
3. **Node.js:** nodig om de frontend te bouwen.

## De frontend bouwen

```powershell
cd C:\Users\jdts\opencode\savaco\xrmpocket\web
npm run build
```

De build schrijft naar `backend\XrmPocket.Api\wwwroot`. Die map is niet in git.

## De backend bouwen

Stop eerst de draaiende service. Zolang het proces draait, zijn de DLL's vergrendeld en mislukt de build.

```powershell
$listener = Get-NetTCPConnection -LocalPort 4108 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
if ($listener) { Stop-Process -Id $listener.OwningProcess -Force }
dotnet build backend\XrmPocket.Api\XrmPocket.Api.csproj -p:TargetFramework=net10.0 -p:UseAppHost=false --no-incremental
```

`--no-incremental` is nodig na elke frontend-build. Anders wordt de nieuwe `wwwroot` niet gekopieerd en zie je oude schermen.

## De service starten

```powershell
Start-Process dotnet -ArgumentList 'bin\Debug\net10.0\XrmPocket.Api.dll', '--urls', 'http://0.0.0.0:4108' `
  -WorkingDirectory 'C:\Users\jdts\opencode\savaco\xrmpocket\backend\XrmPocket.Api' -WindowStyle Hidden `
  -RedirectStandardOutput "$env:LOCALAPPDATA\Temp\opencode\xrmpocket-api.out" `
  -RedirectStandardError "$env:LOCALAPPDATA\Temp\opencode\xrmpocket-api.err"
```

**Belangrijk:** geef `--urls http://0.0.0.0:4108` altijd mee. Met `--urls http://127.0.0.1:4108` is de service alleen lokaal bereikbaar, en dan kunnen andere apparaten op het tailnet er niet bij. De instelling `Urls` in `appsettings.json` staat ook op `0.0.0.0`, maar `--urls` overschrijft die.

Controleren of hij draait:

```powershell
Get-NetTCPConnection -LocalPort 4108 -State Listen | Select-Object LocalAddress, OwningProcess
Invoke-WebRequest http://127.0.0.1:4108/api/health -UseBasicParsing
```

Bij `LocalAddress 0.0.0.0` is de service bereikbaar voor het tailnet.

Bereikbaar via:
- `http://laptop-savaco:4108`
- `http://100.106.42.89:4108`

## De LiteLLM-proxy (Copilot)

De proxy draait als geplande taak **`XrmPocket Copilot-proxy`**. Die start bij het inloggen op Windows en luistert alleen op `127.0.0.1:4000`.

- Status: `Get-ScheduledTask -TaskName 'XrmPocket Copilot-proxy'`
- Starten: `Start-ScheduledTask -TaskName 'XrmPocket Copilot-proxy'`
- Stoppen: stop het proces dat op poort 4000 luistert.
- Start-script: `secrets\start-litellm.ps1`. Het leest de sleutel uit `secrets\litellm-key.txt` en start `litellm.exe` met `secrets\litellm-config.yaml`.

**Eenmalige GitHub-login** (opnieuw nodig als de token verloopt):

```powershell
python secrets\copilot-login.py
```

Volg de code en link in het venster. Daarna `Start-ScheduledTask` om de proxy opnieuw te laten oppakken.

Tailscale maakt de proxy via HTTPS beschikbaar:

```powershell
tailscale serve --bg --https=8443 http://127.0.0.1:4000
tailscale serve status
```

Controleer of de proxy werkt:

```powershell
$key = (Get-Content secrets\litellm-key.txt -Raw).Trim()
Invoke-RestMethod -Uri 'https://laptop-savaco.tail3d6a66.ts.net:8443/v1/models' -Headers @{Authorization="Bearer $key"}
```

In XrmPocket stel je dit in onder **Globale instellingen → AI-assistent**:
- Provider: OpenAI-compatible / lokaal model
- Basis-URL: `https://laptop-savaco.tail3d6a66.ts.net:8443/v1/`
- API-sleutel: inhoud van `secrets\litellm-key.txt`

## Gebruikers en rechten

- **Beheer:** tandwiel rechtsboven → tabblad **Gebruikers** (alleen voor beheerders).
- **Bestand:** `~/.config/xrmpocket/users.json`. Wachtwoorden zijn gehashed (PBKDF2).
- **Rechten:** `admin`, `sql-read`, `sql-write`, `fetchxml`, `ribbon`, `transporter`, `security`, `ai`.
- **Regels in de server:** je kunt je eigen beheerdersrecht niet afnemen of je account uitschakelen. Er moet altijd minstens één actieve beheerder zijn.
- **Routes:** de regels staan in `backend\XrmPocket.Api\Auth\AccessGate.cs` (`RequiredPermission`). Een onbekende `/api`-route vereist beheer.

## Veelvoorkomende problemen

| Symptoom | Oorzaak | Oplossing |
|---|---|---|
| Build faalt op `XrmPocket.Api.dll ... locked` | service draait nog | stop het proces op poort 4108 en bouw opnieuw |
| Build faalt op `wwwroot\assets\index-....js can not be found` | verouderde cache | bouw met `--no-incremental` |
| Oud scherm na een wijziging | browsercache of oude `wwwroot` | `Ctrl+F5`, en herbouw de backend |
| Andere apparaten krijgen geen verbinding | service op `127.0.0.1` gestart | herstart met `--urls http://0.0.0.0:4108` |
| AI geeft HTTP 502 | proxy draait niet of Tailscale Serve is weg | `Get-ScheduledTask`, `tailscale serve status` |
| AI geeft HTTP 400 met device-code | GitHub-login verlopen | `python secrets\copilot-login.py` |
| AI geeft HTTP 401 | verkeerde sleutel in XrmPocket | controleer `secrets\litellm-key.txt` |

## Tests

```powershell
dotnet run --project tests\SqlAiSettings.Tests\SqlAiSettings.Tests.csproj
node --test web\tests\connectionProfiles.test.ts web\tests\sqlErrorLocation.test.ts
```

## LiteLLM-versie en aanpassing

- Geïnstalleerde versie: **LiteLLM 1.111.1**, via `python -m pip install "litellm[proxy]"`.
- De Swagger-pagina op `http://127.0.0.1:4000/` toont "LiteLLM API - For XRM Pocket". Dat is een aanpassing in de LiteLLM-bronbestanden, en de titel is in de gratis versie niet via instellingen te wijzigen.
- **Na elke update van LiteLLM** moet je dit opnieuw doen. Een update zet de originele bestanden terug:

  ```powershell
  python -m pip install --upgrade "litellm[proxy]"
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\apply-litellm-xrmpocket-branding.ps1
  ```

  Het script maakt een back-up van `proxy_server.py` (`.original`) en past alleen de titel en beschrijving aan. Als er een foutmelding komt dat een tekst niet gevonden is, is de LiteLLM-versie gewijzigd. Pas het script dan aan.
- Herstart daarna de proxy: stop het proces op poort 4000 en start de geplande taak `XrmPocket Copilot-proxy` opnieuw.
