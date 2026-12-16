# SQL AI-assistent

## Instellen

Open het tandwiel in de bovenbalk: **Globale instellingen → AI-assistent**.

- Provider: Geen, OpenAI of OpenAI-compatible/lokaal.
- API-basis-URL: bijvoorbeeld `https://api.openai.com/v1/`, zonder `chat/completions`.
- Model-ID: de exacte ID die de gekozen provider aanbiedt.
- API-sleutel: leeg laten behoudt de bestaande sleutel alleen bij dezelfde provider en endpoint.
- Bij het wijzigen van de provider/endpoint moet de sleutel opnieuw worden ingevuld, zodat geen oude sleutel naar een andere server gaat.
- HTTP is alleen toegestaan voor localhost; andere endpoints vereisen HTTPS.
- Een lokaal OpenAI-compatible model kan zonder API-sleutel werken.

De instellingen gelden serverbreed en zijn direct actief, zonder herstart. Gebruik HTTPS om API-sleutels vanaf andere apparaten in te voeren.

## Opslag

De configuratie staat buiten de repository in `~/.config/xrmpocket/ai-settings.json`. De API-sleutel wordt beschermd met ASP.NET Data Protection; de bijbehorende sleutels staan in `~/.config/xrmpocket/ai-protection-keys/`. Bewaar beide veilig als je een back-up maakt. De API geeft alleen `hasApiKey` terug, nooit de sleutel zelf.

Zolang er nog geen UI-configuratie opgeslagen is, worden de eerdere omgevingsvariabelen als terugval gebruikt: `XRMPOCKET_AI_API_KEY`, `XRMPOCKET_AI_MODEL` en `XRMPOCKET_AI_BASE_URL`.

## Gebruik

De knop **AI-assistent** in de SQL-werkbalk opent het vraagpaneel. Je kunt gekozen SQL en de laatste fout optioneel meesturen en vooraf bekijken. Alleen na **Verzenden** gaat de vraag naar de provider. Er worden geen resultaatrecords of Dataverse-credentials toegevoegd. De AI kan geen SQL uitvoeren of automatisch in de editor invoegen.

## Instellingenschermen

- **Globaal (bovenbalk):** demo-verbinding verbergen, voorbeeldqueries, max. rijen en AI-providerconfiguratie.
- **SQL (tandwiel naast de tooltabs):** VIM-modus en eigen SQL-/JavaScript-functies.
- **FetchXML:** eigen gereedschapsinstellingen, niet de globale configuratie.

## Testen

```powershell
dotnet run --project tests/SqlAiSettings.Tests/SqlAiSettings.Tests.csproj
```

Deze tests gebruiken een geïsoleerde configuratiemap en een lokale nep-provider. Ze controleren opslag, sleutelbescherming, behoud/verwijderen bij providerwissel en direct gebruik zonder herstart. Er wordt geen externe AI-provider of Dataverse aangeroepen.

## Copilot via een lokale proxy (LiteLLM)

Met een lokale proxy kan XrmPocket je bestaande GitHub Copilot-abonnement gebruiken, zonder extra abonnement. XrmPocket praat met de proxy als OpenAI-compatibele API. De proxy vertaalt dat naar Copilot. Dit gebruikt een niet-officiële koppeling. Controleer zelf of dit past binnen je Copilot-voorwaarden en het beleid van je werkgever.

### Eenmalige installatie

1. Installeer LiteLLM: `python -m pip install "litellm[proxy]"`.
2. Maak een proxy-sleutel aan en bewaar die in `secrets\litellm-key.txt` (niet in git).
3. Zet de modellen in `secrets\litellm-config.yaml`, bijvoorbeeld `github_copilot/gpt-4o` en `github_copilot/claude-haiku-5.5`.
4. Log eenmalig in op GitHub via het Copilot-device-login-script (`secrets\copilot-login.py`). Dit moet buiten de proxy, omdat de proxy de inlog niet zelf kan doen. Open de link, voer de code in, en de token wordt opgeslagen in je gebruikersprofiel.
5. Maak de Tailscale-koppeling aan, zodat de proxy op je tailnet beschikbaar is via HTTPS: `tailscale serve --bg --https=8443 http://127.0.0.1:4000`.

### Automatisch starten

De proxy draait als geplande taak `XrmPocket Copilot-proxy`. Die start bij het inloggen op Windows, zonder venster. De taak leest de sleutel uit `secrets\litellm-key.txt` en luistert alleen op `127.0.0.1:4000`. Tailscale maakt die poort beschikbaar.

Controleren of hij draait: `Get-ScheduledTask -TaskName 'XrmPocket Copilot-proxy'`. Handmatig starten: `Start-ScheduledTask -TaskName 'XrmPocket Copilot-proxy'`.

### Instellen in XrmPocket

Ga naar **Globale instellingen → AI-assistent**:

- **AI-provider:** OpenAI-compatible / lokaal model
- **API-basis-URL:** `https://<tailnet-naam>:8443/v1/`
- **API-sleutel:** de inhoud van `secrets\litellm-key.txt`
- **Model:** klik op **Vernieuw** en kies het gewenste model

### Storingen

- **HTTP 400, device-code login:** de GitHub-login is verlopen. Herhaal stap 4.
- **Verbinding geweigerd:** controleer of de geplande taak draait en of Tailscale-serve actief is (`tailscale serve status`).
- **HTTP 401:** de API-sleutel in XrmPocket klopt niet met die in `secrets\litellm-key.txt`.

Voor de proxy-versie en de aanpassing van de Swagger-pagina: zie `docs\starten-en-beheer.md` (sectie "LiteLLM-versie en aanpassing"). Na een update van LiteLLM moet die aanpassing opnieuw gedraaid worden.
