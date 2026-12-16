import { useEffect, useRef, useState } from 'react'

interface PendingProposal {
  id: string
  number?: number
  title: string
  connectionName: string
  production: boolean
  createdBy: string | null
  plan: string[]
  status: string
}

const CHECK_INTERVAL_MS = 20_000
const TOAST_MS = 7_000

export function ApprovalBell({ onOpen }: { onOpen: () => void }) {
  const [pending, setPending] = useState<PendingProposal[]>([])
  const [open, setOpen] = useState(false)
  const [toast, setToast] = useState<PendingProposal | null>(null)
  const seen = useRef<Set<string> | null>(null)
  const wrapRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    let cancelled = false
    async function check() {
      try {
        const response = await fetch('/api/prt/proposals')
        if (!response.ok) return
        const data = (await response.json()) as { proposals?: PendingProposal[] }
        if (cancelled) return
        const waiting = (data.proposals ?? []).filter((p) => p.status === 'pending')
        setPending(waiting)
        if (seen.current === null) {
          seen.current = new Set(waiting.map((p) => p.id))
          return
        }
        const fresh = waiting.find((p) => !seen.current?.has(p.id))
        waiting.forEach((p) => seen.current?.add(p.id))
        if (fresh) setToast(fresh)
      } catch {
        // Stil: de melding mag de werkbalk niet blokkeren.
      }
    }
    void check()
    const timer = window.setInterval(() => void check(), CHECK_INTERVAL_MS)
    return () => {
      cancelled = true
      window.clearInterval(timer)
    }
  }, [])

  useEffect(() => {
    if (!toast) return
    const timer = window.setTimeout(() => setToast(null), TOAST_MS)
    return () => window.clearTimeout(timer)
  }, [toast])

  useEffect(() => {
    if (!open) return
    function onDown(event: MouseEvent) {
      if (!wrapRef.current?.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', onDown)
    return () => document.removeEventListener('mousedown', onDown)
  }, [open])

  function view() {
    setOpen(false)
    setToast(null)
    onOpen()
    window.setTimeout(() => window.dispatchEvent(new Event('prt-proposals-changed')), 300)
  }

  const count = pending.length

  return (
    <div className="approval-bell" ref={wrapRef}>
      <button
        className="ghost icon-button"
        onClick={() => setOpen((value) => !value)}
        aria-label={`Voorstellen wachtend op goedkeuring: ${count}`}
        title={count === 0 ? 'Geen voorstellen wachtend' : `${count} voorstel(len) wachten op goedkeuring`}
      >
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9" />
          <path d="M13.73 21a2 2 0 0 1-3.46 0" />
        </svg>
        {count > 0 && <span className="bell-badge">{count}</span>}
      </button>

      {open && (
        <div className="bell-panel" role="dialog" aria-label="Voorstellen wachtend op goedkeuring">
          <div className="bell-panel-head">Wacht op goedkeuring</div>
          {count === 0 && <p className="meta bell-empty">Geen voorstellen wachtend.</p>}
          <ul>
            {pending.map((proposal) => (
              <li key={proposal.id}>
                <button className="bell-item" onClick={view}>
                  <strong>{proposal.number ? `#${proposal.number} ` : ''}{proposal.title}</strong>
                  <span className="meta">{proposal.connectionName}{proposal.production ? ' · PRODUCTIE' : ''} · {proposal.plan.length} actie(s) · door {proposal.createdBy ?? 'onbekend'}</span>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}

      {toast && (
        <div className="bell-toast" role="status">
          <div>
            <strong>Nieuw voorstel</strong>
            <span className="meta"> {toast.number ? `#${toast.number} ` : ''}{toast.title}</span>
          </div>
          <div className="bell-toast-actions">
            <button className="run small" onClick={view}>Bekijken</button>
            <button className="ghost small" onClick={() => setToast(null)} aria-label="Sluiten">×</button>
          </div>
        </div>
      )}
    </div>
  )
}
