import { useEffect, useState } from 'react'
import { ProposalPreview, type Action } from './PrtPreview'

interface ProposalSummary {
  id: string
  number?: number
  createdUtc: string
  createdBy: string | null
  title: string
  description: string
  connectionId: string
  connectionName: string
  production: boolean
  plan: string[]
  status: string
  decidedBy: string | null
  results: string[]
  failureReason?: string | null
  permissionFailure?: boolean
  attempts?: number
  history?: string[]
  actions?: Action[]
  dependsOn?: string[]
}

const STATUS_LABELS: Record<string, { label: string; className: string }> = {
  pending: { label: 'Wacht op goedkeuring', className: 'badge-pending' },
  executed: { label: 'Uitgevoerd', className: 'badge-ok' },
  failed: { label: 'Mislukt', className: 'badge-failed' },
  rejected: { label: 'Afgewezen', className: 'badge-rejected' },
}

function StatusBadge({ status }: { status: string }) {
  const info = STATUS_LABELS[status] ?? { label: status, className: 'badge-rejected' }
  return <span className={`prt-badge ${info.className}`}>{info.label}</span>
}

const RECENT_WINDOW_MS = 3 * 60 * 60 * 1000

function createdTime(proposal: ProposalSummary): number {
  return Date.parse(proposal.createdUtc)
}

function ProposalHistory({ proposals }: { proposals: ProposalSummary[] }) {
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [status, setStatus] = useState('all')
  const [text, setText] = useState('')
  const [expandedId, setExpandedId] = useState<string | null>(null)

  const query = text.trim().toLowerCase()
  const fromTime = from ? Date.parse(from) : null
  const toTime = to ? Date.parse(to) : null
  const filtered = proposals
    .filter((p) => {
      const created = createdTime(p)
      if (fromTime !== null && created < fromTime) return false
      if (toTime !== null && created > toTime) return false
      if (status !== 'all' && p.status !== status) return false
      if (!query) return true
      const haystack = [p.number ? `#${p.number}` : '', p.title, p.description, p.connectionName, p.createdBy ?? '', ...p.plan]
        .join(' ')
        .toLowerCase()
      return haystack.includes(query)
    })
    .sort((a, b) => createdTime(b) - createdTime(a))

  return (
    <div className="prt-history-view">
      <div className="prt-filters">
        <label className="field">
          <span>Vanaf</span>
          <input type="datetime-local" value={from} onChange={(event) => setFrom(event.target.value)} />
        </label>
        <label className="field">
          <span>Tot</span>
          <input type="datetime-local" value={to} onChange={(event) => setTo(event.target.value)} />
        </label>
        <label className="field">
          <span>Status</span>
          <select value={status} onChange={(event) => setStatus(event.target.value)}>
            <option value="all">Alle</option>
            <option value="pending">Wacht op goedkeuring</option>
            <option value="executed">Uitgevoerd</option>
            <option value="failed">Mislukt</option>
            <option value="rejected">Afgewezen</option>
          </select>
        </label>
        <label className="field">
          <span>Zoeken in inhoud</span>
          <input type="search" value={text} placeholder="Titel, actie, env var, agent…" onChange={(event) => setText(event.target.value)} />
        </label>
        <button className="ghost small" onClick={() => { setFrom(''); setTo(''); setStatus('all'); setText('') }}>Filters wissen</button>
      </div>
      <p className="meta">{filtered.length} van {proposals.length} voorstellen</p>
      {filtered.map((proposal) => {
        const open = expandedId === proposal.id
        return (
          <article key={proposal.id} className={`prt-card prt-card-${proposal.status} prt-history-row`}>
            <button className="prt-history-toggle" aria-expanded={open} onClick={() => setExpandedId(open ? null : proposal.id)}>
              <span className="meta">{new Date(proposal.createdUtc).toLocaleString('nl-NL')}</span>{' '}
              <strong>{proposal.number ? `#${proposal.number} ` : ''}{proposal.title}</strong>{' '}
              <StatusBadge status={proposal.status} />{' '}
              <span className="meta">{proposal.connectionName} · {proposal.createdBy ?? 'onbekend'}</span>
              <span className="prt-history-chevron">{open ? '▾' : '▸'}</span>
            </button>
            {open && (
              <>
                {proposal.description && <p className="prt-description">{proposal.description}</p>}
                <div className="prt-block-label">Wat er in Dataverse veranderde</div>
                <ProposalPreview actions={proposal.actions ?? []} production={proposal.production} title={proposal.title} />
                <div className="prt-block-label">Plan</div>
                <ol className="prt-plan">
                  {proposal.plan.map((line, index) => <li key={index}>{line}</li>)}
                </ol>
                {proposal.results.length > 0 && (
                  <>
                    <div className="prt-block-label">Resultaat</div>
                    <ul className="prt-results">
                      {proposal.results.map((line, index) => <li key={index}>{line}</li>)}
                    </ul>
                  </>
                )}
                {proposal.failureReason && (
                  <div className="prt-reason">
                    <div className="prt-block-label">Reden van de fout</div>
                    <p>{proposal.failureReason}</p>
                  </div>
                )}
                {proposal.decidedBy && <p className="meta">Beslist door {proposal.decidedBy}</p>}
                {proposal.history && proposal.history.length > 0 && (
                  <details className="prt-history">
                    <summary>Eerdere pogingen ({proposal.history.length})</summary>
                    <ul>{proposal.history.map((line, index) => <li key={index}>{line}</li>)}</ul>
                  </details>
                )}
              </>
            )}
          </article>
        )
      })}
    </div>
  )
}

function envClass(proposal: ProposalSummary): string {
  const name = proposal.connectionName.toUpperCase()
  if (proposal.production || name.includes('PRD')) return 'env-prd'
  if (name.includes('ACC')) return 'env-acc'
  if (name.includes('TEST')) return 'env-test'
  if (name.includes('DEV')) return 'env-dev'
  return 'env-other'
}

function ProposalHeader({ proposal }: { proposal: ProposalSummary }) {
  return (
    <header className="prt-card-head">
      <div>
        <span className="prt-number">{proposal.number ? `#${proposal.number}` : ''}</span>
        <strong className="prt-title">{proposal.title}</strong>
      </div>
      <StatusBadge status={proposal.status} />
      <span className={`prt-env ${envClass(proposal)}`}>OMGEVING: {proposal.connectionName}{proposal.production ? ' · PRODUCTIE' : ''}</span>
      <div className="prt-meta">
        <span>{proposal.connectionName}</span>
        {proposal.production && <span className="prt-prod">PRODUCTIE</span>}
        <span>door {proposal.createdBy ?? 'onbekend'}</span>
        <span>{new Date(proposal.createdUtc).toLocaleString('nl-BE')}</span>
      </div>
    </header>
  )
}

function EnvVarEditor({ proposal, draft, onDraft, onSaved }: { proposal: ProposalSummary; draft: Record<string, string>; onDraft: (values: Record<string, string>) => void; onSaved: () => void }) {
  const envActions = (proposal.actions ?? []).filter((a) => a.type === 'envvar-set')
  const values = draft
  const setValues = onDraft
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  if (envActions.length === 0) return null

  async function save() {
    setSaving(true)
    setError('')
    try {
      const filled = Object.fromEntries(Object.entries(values).filter(([, v]) => v.trim() !== ''))
      if (Object.keys(filled).length === 0) throw new Error('Vul minstens één waarde in.')
      const response = await fetch(`/api/prt/proposals/${proposal.id}/envvars`, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ values: filled }),
      })
      const data = (await response.json().catch(() => ({}))) as { error?: string }
      if (!response.ok) throw new Error(data.error ?? 'Opslaan mislukt.')
      setValues({})
      onSaved()
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="prt-envvars">
      <div className="prt-block-label">Omgevingsvariabelen in {proposal.connectionName}</div>
      {envActions.map((a) => {
        const name = a.name ?? ''
        const current = a.currentValue
        const inProposal = !!a.secureConfiguration
        return (
          <div key={name} className="prt-envvar-row">
            <code className="prt-envvar-name">{name}</code>
            <span className="meta">
              huidig: {current === null || current === undefined ? 'bestaat nog niet' : current === '' ? 'leeg' : current}
              {inProposal ? ' · waarde in voorstel ingesteld' : ''}
            </span>
            <input
              type="text"
              autoComplete="off"
              value={values[name] ?? ''}
              placeholder={current ? 'Nieuwe waarde (laat leeg om te behouden)' : 'Waarde invullen'}
              onChange={(event) => setValues({ ...values, [name]: event.target.value })}
            />
          </div>
        )
      })}
      {error && <p className="notice error">{error}</p>}
      <div className="prt-actions">
        <button className="ghost small" disabled={saving} onClick={() => void save()}>{saving ? 'Opslaan…' : 'Waarden opslaan in voorstel'}</button>
      </div>
    </div>
  )
}

export function PrtProposals() {
  const [proposals, setProposals] = useState<ProposalSummary[]>([])
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const [envPrompt, setEnvPrompt] = useState<{ proposal: ProposalSummary; values: Record<string, string>; confirmed: boolean } | null>(null)
  const [view, setView] = useState<'recent' | 'all'>('recent')
  const [expandedRecent, setExpandedRecent] = useState<string | null>(null)
  const [drafts, setDrafts] = useState<Record<string, Record<string, string>>>({})

  async function load() {
    const response = await fetch('/api/prt/proposals')
    const data = (await response.json()) as { proposals?: ProposalSummary[]; error?: string }
    if (!response.ok) throw new Error(data.error ?? 'Voorstellen laden mislukt.')
    setProposals(data.proposals ?? [])
  }

  useEffect(() => {
    load().catch((err) => setMessage(err instanceof Error ? err.message : String(err)))
  }, [])

  useEffect(() => {
    const reload = () => {
      load().catch((err) => setMessage(err instanceof Error ? err.message : String(err)))
    }
    window.addEventListener('prt-proposals-changed', reload)
    return () => window.removeEventListener('prt-proposals-changed', reload)
  }, [])

  async function decide(proposal: ProposalSummary, approve: boolean) {
    const reason = approve ? undefined : window.prompt('Reden voor afwijzen (optioneel):') ?? undefined
    if (approve && proposal.actions?.some((a) => a.type === 'envvar-set' || a.type === 'solution-import')) {
      setEnvPrompt({ proposal, values: { ...(drafts[proposal.id] ?? {}) }, confirmed: false })
      return
    }
    if (approve) {
      const question = `Voorstel "${proposal.title}" goedkeuren en ${proposal.plan.length} actie(s) uitvoeren op ${proposal.connectionName}?`
      if (!window.confirm(question)) return
      if (proposal.production && !window.confirm('Laatste bevestiging: wijzigingen in PRODUCTIE uitvoeren?')) return
    }
    await sendDecision(proposal, approve, reason, {}, false)
  }

  async function sendDecision(proposal: ProposalSummary, approve: boolean, reason: string | undefined, envValues: Record<string, string>, extraConfirmed: boolean) {
    setBusy(true)
    setMessage('')
    try {
      const response = await fetch(`/api/prt/proposals/${proposal.id}/decision`, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ approve, reason, productionConfirmed: proposal.production && approve, extraConfirmed, envVarValues: envValues }),
      })
      const data = (await response.json().catch(() => ({}))) as { error?: string; status?: string }
      if (!response.ok && !data.status) throw new Error(data.error ?? 'Beslissing mislukt.')
      setMessage(data.status === 'failed'
        ? 'Het voorstel is mislukt. De reden staat hieronder.'
        : `Voorstel ${approve ? 'uitgevoerd' : 'afgewezen'}.`)
      await load()
    } catch (err) {
      setMessage(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }

  function submitEnvPrompt() {
    if (!envPrompt) return
    const { proposal, values, confirmed } = envPrompt
    const missing = (proposal.actions ?? [])
      .filter((a) => a.type === 'envvar-set' && !values[a.name ?? ''] && a.name && !a.secureConfiguration)
      .map((a) => a.name)
    if (missing.length > 0) {
      setMessage(`Vul een waarde in voor: ${missing.join(', ')}`)
      return
    }
    if (!confirmed) {
      setMessage('Bevestig eerst dat je in deze omgeving wilt schrijven.')
      return
    }
    if (proposal.production && !window.confirm('Laatste bevestiging: wijzigingen in PRODUCTIE uitvoeren?')) return
    setEnvPrompt(null)
    void sendDecision(proposal, true, undefined, values, true)
  }

  async function retry(proposal: ProposalSummary) {
    if (!window.confirm(`Voorstel "${proposal.title}" opnieuw in de wachtrij zetten? Je moet het daarna opnieuw goedkeuren.`)) return
    setBusy(true)
    setMessage('')
    try {
      const response = await fetch(`/api/prt/proposals/${proposal.id}/retry`, { method: 'POST' })
      const data = (await response.json().catch(() => ({}))) as { error?: string }
      if (!response.ok) throw new Error(data.error ?? 'Opnieuw proberen mislukt.')
      setMessage('Voorstel staat weer in de wachtrij. Keur het opnieuw goed om het uit te voeren.')
      await load()
    } catch (err) {
      setMessage(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }

  const recent = proposals.filter((proposal) => Date.now() - createdTime(proposal) <= RECENT_WINDOW_MS)
  const older = proposals.length - recent.length
  const blockersOf = (proposal: ProposalSummary) =>
    (proposal.dependsOn ?? [])
      .map((id) => proposals.find((p) => p.id === id))
      .filter((p): p is ProposalSummary => !!p && p.status !== 'executed')
  const pending = recent.filter((proposal) => proposal.status === 'pending')
  const decided = recent.filter((proposal) => proposal.status !== 'pending').slice(0, 10)

  return (
    <section className="prt-proposals">
      {envPrompt && (
        <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Omgevingsvariabelen invullen">
          <div className="modal env-prompt">
            <div className="modal-head">
              <h2>Goedkeuren: omgevingsvariabelen</h2>
              <button className="ghost small" onClick={() => setEnvPrompt(null)}>Sluiten</button>
            </div>
            <div className="modal-body">
              <p className="notice error">
                Doelomgeving: <strong>{envPrompt.proposal.connectionName}</strong>
                {envPrompt.proposal.production ? ' · PRODUCTIE' : ''}. De waarden worden alleen voor deze goedkeuring gebruikt en niet opgeslagen.
              </p>
              {(envPrompt.proposal.actions ?? []).filter((a) => a.type === 'envvar-set').map((a) => (
                <label key={a.name ?? ''} className="field">
                  <span>{a.name} {a.secureConfiguration ? <span className="meta">(in het voorstel ingesteld: laat leeg om die te gebruiken)</span> : <span className="meta">(nieuw, invullen verplicht)</span>}</span>
                  <input
                    type="text"
                    autoComplete="off"
                    value={envPrompt.values[a.name ?? ''] ?? ''}
                    placeholder={a.secureConfiguration ? 'Laat leeg om de waarde uit het voorstel te gebruiken' : 'Vul de waarde in'}
                    onChange={(event) => setEnvPrompt({ ...envPrompt, values: { ...envPrompt.values, [a.name ?? '']: event.target.value } })}
                  />
                </label>
              ))}
              <label className="field field-inline">
                <input type="checkbox" checked={envPrompt.confirmed} onChange={(event) => setEnvPrompt({ ...envPrompt, confirmed: event.target.checked })} />
                Ik begrijp dat dit schrijft in {envPrompt.proposal.connectionName}.
              </label>
              <div className="prt-actions">
                <button className="run small" disabled={busy} onClick={submitEnvPrompt}>Goedkeuren en uitvoeren</button>
                <button className="ghost small" onClick={() => setEnvPrompt(null)}>Annuleren</button>
              </div>
            </div>
          </div>
        </div>
      )}
      <h3>Voorstellen van agents</h3>
      {message && <p className="notice" role="status">{message}</p>}

      <div className="prt-view-tabs" role="tablist">
        <button className={`ghost small ${view === 'recent' ? 'active' : ''}`} role="tab" aria-selected={view === 'recent'} onClick={() => setView('recent')}>Laatste 3 uur</button>
        <button className={`ghost small ${view === 'all' ? 'active' : ''}`} role="tab" aria-selected={view === 'all'} onClick={() => setView('all')}>Alle voorstellen ({proposals.length})</button>
      </div>

      {view === 'all' ? <ProposalHistory proposals={proposals} /> : (
        <>
      {older > 0 && <p className="meta">{older} oudere voorstel(len) zie je onder "Alle voorstellen".</p>}
      <div className="prt-section-title">Wacht op jouw goedkeuring ({pending.length})</div>
      {pending.length === 0 && <p className="meta">Er is niets om goed te keuren.</p>}
      {pending.map((proposal) => (
        <article key={proposal.id} className="prt-card prt-card-pending">
          <ProposalHeader proposal={proposal} />
          {proposal.description && <p className="prt-description">{proposal.description}</p>}
          <div className="prt-block-label">Wat er in Dataverse verandert</div>
          <ProposalPreview actions={proposal.actions ?? []} production={proposal.production} title={proposal.title} />
          {blockersOf(proposal).length > 0 && (
            <p className="notice error">
              Wacht op {blockersOf(proposal).map((b) => `voorstel #${b.number ?? '?'} (${b.status})`).join(', ')}. Goedkeuren kan pas als dat uitgevoerd is.
            </p>
          )}
          <EnvVarEditor
            proposal={proposal}
            draft={drafts[proposal.id] ?? {}}
            onDraft={(next) => setDrafts((current) => ({ ...current, [proposal.id]: next }))}
            onSaved={() => {
              setDrafts((current) => ({ ...current, [proposal.id]: {} }))
              void load()
            }}
          />
          <details className="prt-history">
            <summary>Tekstversie van het plan</summary>
            <ol className="prt-plan">
              {proposal.plan.map((line, index) => (
                <li key={index}>{line}</li>
              ))}
            </ol>
          </details>
          <div className="prt-actions">
            <button className="run small" disabled={busy || blockersOf(proposal).length > 0} onClick={() => void decide(proposal, true)}>Goedkeuren en uitvoeren</button>
            <button className="ghost small danger" disabled={busy} onClick={() => void decide(proposal, false)}>Afwijzen</button>
          </div>
        </article>
      ))}

      <div className="prt-section-title">Recent beslist ({decided.length})</div>
      {decided.length === 0 && <p className="meta">Nog geen beslissingen.</p>}
      {decided.map((proposal) => {
        const canRetry = proposal.status === 'failed' && proposal.permissionFailure && !proposal.results.some((r) => r.includes(': ok'))
        const succeeded = proposal.results.filter((r) => r.includes(': ok'))
        const failed = proposal.results.filter((r) => r.includes('FOUT'))
        return (
          <article key={proposal.id} className={`prt-card prt-card-${proposal.status}`}>
            <ProposalHeader proposal={proposal} />
            {proposal.status === 'failed' && proposal.failureReason && (
              <div className="prt-reason">
                <div className="prt-block-label">Reden van de fout</div>
                <p>{proposal.failureReason}</p>
                <p className="meta">
                  {proposal.permissionFailure
                    ? 'Oorzaak: ontbrekend recht. Je kunt het opnieuw proberen na het toekennen van het recht.'
                    : 'Oorzaak: geen rechtenprobleem. Corrigeer de configuratie en dien een nieuw voorstel in.'}
                </p>
              </div>
            )}
            {succeeded.length > 0 && (
              <>
                <div className="prt-block-label">Uitgevoerd</div>
                <ul className="prt-results prt-results-ok">
                  {succeeded.map((line, index) => <li key={index}>{line}</li>)}
                </ul>
              </>
            )}
            {failed.length > 0 && proposal.status !== 'failed' && (
              <ul className="prt-results prt-results-fail">
                {failed.map((line, index) => <li key={index}>{line}</li>)}
              </ul>
            )}
            {expandedRecent === proposal.id && (
              <>
                <div className="prt-block-label">Wat er in Dataverse veranderde</div>
                <ProposalPreview actions={proposal.actions ?? []} production={proposal.production} title={proposal.title} />
                <div className="prt-block-label">Plan</div>
                <ol className="prt-plan">
                  {proposal.plan.map((line, index) => <li key={index}>{line}</li>)}
                </ol>
              </>
            )}
            <div className="prt-row-end">
              {proposal.decidedBy ? <p className="meta">Beslist door {proposal.decidedBy}</p> : <span />}
              <button
                className="ghost icon-button"
                aria-expanded={expandedRecent === proposal.id}
                aria-label="Toon wat er veranderde"
                title="Toon wat er veranderde"
                onClick={() => setExpandedRecent(expandedRecent === proposal.id ? null : proposal.id)}
              >
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
                  <circle cx="12" cy="12" r="10" />
                  <path d="M12 16v-4M12 8h.01" />
                </svg>
              </button>
            </div>

            {canRetry && (
              <div className="prt-actions">
                <button className="run small" disabled={busy} onClick={() => void retry(proposal)}>Opnieuw proberen</button>
              </div>
            )}
            {proposal.history && proposal.history.length > 0 && (
              <details className="prt-history">
                <summary>Eerdere pogingen ({proposal.history.length})</summary>
                <ul>{proposal.history.map((line, index) => <li key={index}>{line}</li>)}</ul>
              </details>
            )}
          </article>
        )
      })}
        </>
      )}
    </section>
  )
}
