# Past de Swagger-pagina van LiteLLM aan zodat er "For XRM Pocket" op staat.
# Draai dit opnieuw na elke update van litellm (pip install --upgrade "litellm[proxy]").
# Veilig om meerdere keren te draaien: als de aanpassing er al staat, gebeurt er niets.

$ErrorActionPreference = 'Stop'
$python = 'C:\Users\jdts\AppData\Local\Python\pythoncore-3.14-64\python.exe'
$source = & $python -c "import litellm, os; print(os.path.join(os.path.dirname(litellm.__file__), 'proxy', 'proxy_server.py'))"
if (-not (Test-Path $source)) { throw "proxy_server.py niet gevonden: $source" }

$text = [System.IO.File]::ReadAllText($source)
if ($text.Contains('For XRM Pocket')) {
    Write-Output "Al aangepast: $source"
    exit 0
}

$replacements = @(
    @{
        Old = 'title: Final = os.getenv("DOCS_TITLE", "LiteLLM API") if premium_user else "LiteLLM API"'
        New = 'title: Final = os.getenv("DOCS_TITLE", "LiteLLM API") if premium_user else "LiteLLM API - For XRM Pocket"'
    },
    @{
        Old = 'else f"Proxy Server to call 100+ LLMs in the OpenAI format. {custom_swagger_message}\n\n{ui_message}"'
        New = 'else f"For XRM Pocket. Proxy Server to call 100+ LLMs in the OpenAI format. {custom_swagger_message}\n\n{ui_message}"'
    }
)

foreach ($item in $replacements) {
    if (-not $text.Contains($item.Old)) { throw "Verwachte tekst niet gevonden; LiteLLM-versie is mogelijk gewijzigd. Pas dit script aan. Tekst: $($item.Old)" }
}

$backup = "$source.original"
if (-not (Test-Path $backup)) { Copy-Item $source $backup }

foreach ($item in $replacements) { $text = $text.Replace($item.Old, $item.New) }
[System.IO.File]::WriteAllText($source, $text, (New-Object System.Text.UTF8Encoding($false)))
Write-Output "Aangepast: $source (back-up: $backup)"
Write-Output 'Herstart de proxy om de wijziging te zien: Stop-Process op poort 4000, daarna Start-ScheduledTask -TaskName ''XrmPocket Copilot-proxy'''
