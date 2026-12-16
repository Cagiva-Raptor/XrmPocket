import { useEffect, useState } from 'react'
import { SimpleMarkdown } from './SimpleMarkdown'

interface Props {
  sql: string
  error: string | null
  onClose: () => void
  onOpenSettings: () => void
  theme: 'dark' | 'light'
  configurationVersion: number
}

interface Turn {
  role: 'user' | 'assistant'
  content: string
  rating?: 'up' | 'down'
  commenting?: boolean
  comment?: string
  feedbackSent?: boolean
}

const suggestions = ['Hoe gebruik ik NULLIF?', 'Leg deze SQL uit.', 'Maak deze code compacter zonder de werking te wijzigen.', 'Wat veroorzaakt deze fout?']

export function SqlAiPanel({ sql, error, onClose, onOpenSettings, configurationVersion, theme }: Props) {
  const [configured, setConfigured] = useState(false)
  const [model, setModel] = useState('')
  const [prompt, setPrompt] = useState('')
  const [includeSql, setIncludeSql] = useState(false)
  const [includeError, setIncludeError] = useState(false)
  const [thread, setThread] = useState<Turn[]>([])
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    void fetch('/api/sql-ai', { signal: controller.signal }).then(async response => {
      if (!response.ok) throw new Error('AI-configuratie kon niet worden opgehaald.')
      const config = await response.json() as { configured: boolean; model: string | null }
      setConfigured(config.configured)
      setModel(config.model ?? '')
    }).catch(error => { if (!controller.signal.aborted) setMessage(String(error)) })
    return () => controller.abort()
  }, [configurationVersion])

  function updateTurn(index: number, change: Partial<Turn>) {
    setThread(current => current.map((turn, position) => (position === index ? { ...turn, ...change } : turn)))
  }

  async function ask() {
    const question = prompt.trim()
    if (!question || busy) return
    const history = thread.map(({ role, content }) => ({ role, content }))
    setThread(current => [...current, { role: 'user', content: question }])
    setPrompt('')
    setBusy(true)
    setMessage('')
    try {
      const response = await fetch('/api/sql-ai', {
        method: 'POST', headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ prompt: question, sql: includeSql ? sql : null, error: includeError ? error : null, history }),
      })
      const result = await response.json() as { answer?: string; error?: string }
      if (!response.ok) throw new Error(result.error ?? 'De AI-vraag is mislukt.')
      setThread(current => [...current, { role: 'assistant', content: result.answer ?? '' }])
    } catch (err) {
      setThread(current => current.slice(0, -1))
      setPrompt(question)
      setMessage(err instanceof Error ? err.message : String(err))
    } finally { setBusy(false) }
  }

  async function sendFeedback(index: number, rating: 'up' | 'down', comment?: string) {
    const answer = thread[index]
    const question = thread[index - 1]?.content ?? ''
    try {
      const response = await fetch('/api/sql-ai/feedback', {
        method: 'POST', headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ rating, comment: comment?.trim() || null, question, answer: answer.content }),
      })
      if (!response.ok) throw new Error('Feedback kon niet worden opgeslagen.')
      updateTurn(index, { feedbackSent: true, commenting: false })
    } catch (err) {
      setMessage(err instanceof Error ? err.message : String(err))
    }
  }

  function rate(index: number, rating: 'up' | 'down') {
    updateTurn(index, { rating })
    if (rating === 'up') void sendFeedback(index, 'up')
    else updateTurn(index, { rating, commenting: true })
  }

  return (
    <section className="editor sql-ai-panel" aria-label="SQL AI-assistent">
      <div className="editor-head">
        <h2><img src={theme === 'dark' ? '/ai-dark.png' : '/ai-light.png'} width={43} height={43} />SQL AI-assistent</h2>
        <div className="tool-actions">
          {thread.length > 0 && <button className="ghost small" onClick={() => setThread([])}>Nieuw gesprek</button>}
          <button className="ghost small" onClick={onClose}>Sluiten</button>
        </div>
      </div>
      {!configured && <div className="notice">Geen AI-provider ingesteld. Configureer deze via de globale instellingen. <button className="ghost small" onClick={onOpenSettings}>AI instellen</button></div>}
      {configured && <p className="meta">Model: {model}</p>}

      {thread.length > 0 && (
        <div className="ai-thread">
          {thread.map((turn, index) => (
            <div key={index} className={turn.role === 'user' ? 'ai-msg ai-msg-user' : 'ai-msg ai-msg-assistant'}>
              {turn.role === 'user' ? (
                <p>{turn.content}</p>
              ) : (
                <>
                  <div className="sql-ai-answer" aria-live="polite"><SimpleMarkdown text={turn.content} /></div>
                  <div className="ai-feedback">
                    {turn.feedbackSent ? (
                      <span className="meta">Bedankt voor je feedback.</span>
                    ) : (
                      <>
                        <span className="meta">Was dit antwoord nuttig?</span>
                        <button type="button" className={`ghost icon-button${turn.rating === 'up' ? ' active' : ''}`} title="Goed antwoord" aria-label="Goed antwoord" onClick={() => rate(index, 'up')}>
                          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M14 9V5a3 3 0 0 0-3-3l-4 9v11h11.3a2 2 0 0 0 2-1.7l1.4-9A2 2 0 0 0 19.7 9H14zM7 22H4a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2h3" /></svg>
                        </button>
                        <button type="button" className={`ghost icon-button${turn.rating === 'down' ? ' active' : ''}`} title="Fout of onbruikbaar antwoord" aria-label="Fout of onbruikbaar antwoord" onClick={() => rate(index, 'down')}>
                          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M10 15v4a3 3 0 0 0 3 3l4-9V2H5.7a2 2 0 0 0-2 1.7l-1.4 9A2 2 0 0 0 4.3 15H10zm7-13h3a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-3" /></svg>
                        </button>
                      </>
                    )}
                  </div>
                  {turn.commenting && !turn.feedbackSent && (
                    <div className="ai-feedback-comment">
                      <label className="field">
                        <span>Wat ging er mis, of wat moet beter?</span>
                        <textarea rows={2} value={turn.comment ?? ''} onChange={event => updateTurn(index, { comment: event.target.value })} placeholder="Bijvoorbeeld: de SQL gebruikt een tijdelijke tabel, dat werkt niet." />
                      </label>
                      <button className="run small" onClick={() => void sendFeedback(index, 'down', turn.comment)}>Feedback versturen</button>
                    </div>
                  )}
                </>
              )}
            </div>
          ))}
        </div>
      )}

      <div className="tool-actions">
        {suggestions.map(question => (
          <button key={question} className="ghost small" onClick={() => setPrompt(question)}>{question}</button>
        ))}
      </div>
      <label className="field">
        <span>{thread.length ? 'Vervolgvraag' : 'Je vraag'}</span>
        <textarea className="sql-editor plain-editor" rows={3} value={prompt} onChange={event => setPrompt(event.target.value)} placeholder="Stel een vraag over je SQL…" />
      </label>
      <label className="field field-inline"><input type="checkbox" checked={includeSql} onChange={event => setIncludeSql(event.target.checked)} />SQL-context meesturen (selectie bij openen, anders het hele script)</label>
      <label className="field field-inline"><input type="checkbox" checked={includeError} disabled={!error} onChange={event => setIncludeError(event.target.checked)} />Laatste fout meesturen</label>
      {(includeSql || includeError) && <details><summary>Bekijk wat naar de provider gaat</summary><pre className="script-messages">{includeSql ? sql : ''}{includeError ? '\n\n' + error : ''}</pre></details>}
      <p className="hint">Alleen na Verzenden gaat deze vraag naar je AI-provider, samen met het gesprek tot nu toe. Geen resultaatrecords, verbindingsecrets of automatische SQL-uitvoering.</p>
      <button className="run" disabled={!configured || !prompt.trim() || busy} onClick={() => void ask()}>{busy ? 'Antwoord ophalen…' : 'Verzenden'}</button>
      {message && <p className="notice error" role="alert">{message}</p>}
    </section>
  )
}
