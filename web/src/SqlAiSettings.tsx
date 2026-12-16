import { useEffect, useState } from 'react'

interface Configuration {
  provider: 'none' | 'openai' | 'compatible'
  baseUrl: string
  model: string
  configured: boolean
  hasApiKey: boolean
}

export function SqlAiSettings({ onSaved }: { onSaved: () => void }) {
  const [config, setConfig] = useState<Configuration | null>(null)
  const [key, setKey] = useState('')
  const [clearKey, setClearKey] = useState(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [models, setModels] = useState<string[]>([])

  useEffect(() => {
    const controller = new AbortController()
    void fetch('/api/sql-ai', { signal: controller.signal }).then(async response => {
      if (!response.ok) throw new Error('AI-instellingen konden niet worden opgehaald.')
      setConfig(await response.json() as Configuration)
    }).catch(error => { if (!controller.signal.aborted) setError(String(error)) })
    return () => controller.abort()
  }, [])

  useEffect(() => {
    if (config?.configured) void loadModels()
    // Alleen bij het eerste laden van de opgeslagen configuratie.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [config?.configured])

  async function loadModels(draft?: { provider: string; baseUrl: string; apiKey: string | null }) {
    setError('')
    try {
      const response = await fetch('/api/sql-ai/models', {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: draft ? JSON.stringify(draft) : undefined,
      })
      const data = await response.json() as { models?: string[]; error?: string }
      if (!response.ok) throw new Error(data.error ?? 'Modellen ophalen mislukt.')
      setModels(data.models ?? [])
    } catch (error) { setModels([]); setError(error instanceof Error ? error.message : String(error)) }
  }

  async function save() {
    if (!config) return
    setBusy(true)
    setMessage('')
    setError('')
    try {
      const response = await fetch('/api/sql-ai/settings', {
        method: 'PUT', headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ provider: config.provider, baseUrl: config.baseUrl, model: config.model, apiKey: key || null, clearApiKey: clearKey }),
      })
      const data = await response.json() as Configuration & { error?: string }
      if (!response.ok) throw new Error(data.error ?? 'Opslaan mislukt.')
      setConfig(data)
      setKey('')
      setClearKey(false)
      setMessage(data.configured ? 'AI-instellingen opgeslagen en direct actief.' : 'Opgeslagen. AI is uitgeschakeld of er ontbreekt nog een model of sleutel.')
      onSaved()
      if (data.configured) await loadModels()
    } catch (error) { setError(error instanceof Error ? error.message : String(error)) }
    finally { setBusy(false) }
  }

  return (
    <div className="ai-settings">
      <h3>AI-assistent</h3>
      {config && <>
        <p className="hint">Geldt voor alle gebruikers van deze XrmPocket-server. De sleutel wordt versleuteld op de server opgeslagen en nooit teruggestuurd. Gebruik HTTPS bij het invoeren van sleutels.</p>
        <label className="field">
          <span>AI-provider</span>
          <select value={config.provider} disabled={busy} onChange={event => {
            const provider = event.target.value as Configuration['provider']
            setConfig({ ...config, provider, baseUrl: provider === 'openai' ? 'https://api.openai.com/v1/' : config.baseUrl })
          }}>
            <option value="none">Geen (uitgeschakeld)</option>
            <option value="openai">OpenAI</option>
            <option value="compatible">OpenAI-compatible / lokaal model (LiteLLM 1.111.1 — For XRM Pocket)</option>
          </select>
        </label>
        {config.provider !== 'none' && <>
          <label className="field"><span>API-basis-URL</span><input type="url" value={config.baseUrl} disabled={busy} onChange={event => setConfig({ ...config, baseUrl: event.target.value })} placeholder="https://api.openai.com/v1/" /></label>
          <p className="hint">Basis-URL zonder /chat/completions. Voor een lokaal model mag bijvoorbeeld http://localhost:11434/v1/. Bij een andere provider of URL moet de sleutel opnieuw ingevuld worden.</p>
          <label className="field"><span>Model</span>
            <div className="tool-actions">
              <select value={config.model} disabled={busy} onChange={event => setConfig({ ...config, model: event.target.value })}>
                {config.model && !models.includes(config.model) && <option value={config.model}>{config.model}</option>}
                {models.length === 0 && !config.model && <option value="">Geen modellen geladen</option>}
                {models.map(model => <option key={model} value={model}>{model}</option>)}
              </select>
              <button className="ghost small" disabled={busy} onClick={() => void loadModels({ provider: config.provider, baseUrl: config.baseUrl, apiKey: key || null })} title="Modellen ophalen met de ingevulde gegevens">Vernieuw</button>
            </div>
          </label>
          {models.length === 0 && <label className="field"><span>Model-ID (handmatig, als de lijst niet laadt)</span><input value={config.model} disabled={busy} onChange={event => setConfig({ ...config, model: event.target.value })} placeholder="Exacte model-ID, bijvoorbeeld uit github.com/marketplace/models" /></label>}

          <label className="field"><span>API-sleutel {config.hasApiKey ? '(opgeslagen; leeg = behouden voor dezelfde endpoint)' : '(nog niet ingesteld)'}</span><input type="password" autoComplete="new-password" value={key} disabled={busy || clearKey} onChange={event => setKey(event.target.value)} placeholder="Wordt nooit teruggetoond" /></label>
          <label className="field field-inline"><input type="checkbox" checked={clearKey} disabled={busy} onChange={event => setClearKey(event.target.checked)} />Opgeslagen API-sleutel verwijderen</label>
          {config.provider === 'compatible' && <p className="hint">Een lokale server kan zonder API-sleutel werken. SQL-context gaat uitsluitend mee wanneer je die in het vraagpaneel aanvinkt.</p>}
        </>}
        <button className="run" disabled={busy} onClick={() => void save()}>{busy ? 'Opslaan…' : 'AI-instellingen opslaan'}</button>
      </>}
      {message && <p className="notice" role="status">{message}</p>}
      {error && <p className="notice error" role="alert">{error}</p>}
    </div>
  )
}
