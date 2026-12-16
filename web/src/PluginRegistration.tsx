import { useEffect, useMemo, useState } from 'react'
import { runQuery, type CellValue } from './api'
import { PrtProposals } from './PrtProposals'

const STAGES: Record<string, string> = { '10': 'Pre-validatie', '20': 'Pre-operatie', '40': 'Post-operatie' }
const MODES: Record<string, string> = { '0': 'Synchroon', '1': 'Asynchroon' }

const STEPS_SQL = `SELECT step.sdkmessageprocessingstepid, step.name, step.stage, step.mode, step.rank, step.statecode, step.filteringattributes,
       assembly.name AS assemblyname, plugintype.typename AS plugintypename,
       sdkmessage.name AS messagename, filter.primaryobjecttypecode AS entityname
FROM sdkmessageprocessingstep step
LEFT OUTER JOIN plugintype ON plugintype.plugintypeid = step.plugintypeid
LEFT OUTER JOIN pluginassembly assembly ON assembly.pluginassemblyid = plugintype.pluginassemblyid
LEFT OUTER JOIN sdkmessage ON sdkmessage.sdkmessageid = step.sdkmessageid
LEFT OUTER JOIN sdkmessagefilter filter ON filter.sdkmessagefilterid = step.sdkmessagefilterid
ORDER BY assembly.name, plugintype.typename, step.rank`

function cell(value: CellValue | undefined): string {
  if (value === null || value === undefined) return ''
  return String(value)
}

async function postPrt(path: string, body: unknown): Promise<{ executed: boolean; production: boolean; plan?: { action?: string; name?: string; noChange?: boolean } }> {
  const response = await fetch(path, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) })
  const data = (await response.json().catch(() => ({}))) as { error?: string; executed: boolean; production: boolean; plan?: { action?: string; name?: string; noChange?: boolean } }
  if (!response.ok) throw new Error(data.error ?? 'De bewerking is mislukt.')
  return data
}

export function PluginRegistration({ connectionId, maxRows }: { connectionId: string; maxRows: number }) {
  const [rows, setRows] = useState<CellValue[][]>([])
  const [columns, setColumns] = useState<string[]>([])
  const [search, setSearch] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [reloadKey, setReloadKey] = useState(0)
  const [invalidByEntity, setInvalidByEntity] = useState<Record<string, string[]>>({})
  const [validating, setValidating] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    setBusy(true)
    setError('')
    runQuery(STEPS_SQL, connectionId, Math.max(maxRows, 1000), false, controller.signal)
      .then((response) => {
        if (!response.ok) throw new Error(response.error?.message ?? 'Ophalen mislukt.')
        const set = response.resultSets[0]
        setColumns(set?.columns.map((column) => column.name) ?? [])
        setRows(set?.rows ?? [])
      })
      .catch((err) => {
        if (!controller.signal.aborted) setError(err instanceof Error ? err.message : String(err))
      })
      .finally(() => {
        if (!controller.signal.aborted) setBusy(false)
      })
    return () => controller.abort()
  }, [connectionId, maxRows, reloadKey])

  const steps = useMemo(() => {
    const index = (name: string) => columns.indexOf(name)
    return rows.map((row) => ({
      id: cell(row[index('sdkmessageprocessingstepid')]),
      assembly: cell(row[index('assemblyname')]),
      pluginType: cell(row[index('plugintypename')]),
      message: cell(row[index('messagename')]),
      entity: cell(row[index('entityname')]),
      stage: STAGES[cell(row[index('stage')])] ?? cell(row[index('stage')]),
      mode: MODES[cell(row[index('mode')])] ?? cell(row[index('mode')]),
      rank: cell(row[index('rank')]),
      active: cell(row[index('statecode')]) === '0',
      status: cell(row[index('statecode')]) === '0' ? 'Actief' : 'Inactief',
      name: cell(row[index('name')]),
      entityKey: cell(row[index('entityname')]).toLowerCase(),
      filters: cell(row[index('filteringattributes')]).split(',').map((a) => a.trim().toLowerCase()).filter(Boolean),
    }))
  }, [rows, columns])

  useEffect(() => {
    const wanted = new Map<string, Set<string>>()
    for (const step of steps) {
      if (!step.entityKey || step.filters.length === 0) continue
      const set = wanted.get(step.entityKey) ?? new Set<string>()
      step.filters.forEach((a) => set.add(a))
      wanted.set(step.entityKey, set)
    }
    if (wanted.size === 0) {
      setInvalidByEntity({})
      return
    }
    let cancelled = false
    setValidating(true)
    Promise.all(
      [...wanted].map(async ([entity, attributes]) => {
        const response = await fetch('/api/prt/validate', {
          method: 'POST',
          headers: { 'content-type': 'application/json' },
          body: JSON.stringify({ connectionId, entityName: entity, attributes: [...attributes] }),
        })
        const data = (await response.json().catch(() => ({}))) as { invalid?: string[]; error?: string }
        if (!response.ok) throw new Error(data.error ?? `Controle van ${entity} mislukt.`)
        return [entity, data.invalid ?? []] as const
      }),
    )
      .then((results) => {
        if (!cancelled) setInvalidByEntity(Object.fromEntries(results))
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof Error ? err.message : String(err))
      })
      .finally(() => {
        if (!cancelled) setValidating(false)
      })
    return () => {
      cancelled = true
    }
  }, [steps, connectionId])

  function filterCell(step: { entityKey: string; filters: string[] }) {
    const invalid = invalidByEntity[step.entityKey] ?? []
    if (step.filters.length === 0) return <span className="meta">geen</span>
    return (
      <>
        {step.filters.map((attribute, index) => (
          <span key={attribute}>
            {index > 0 && ', '}
            <span className={invalid.includes(attribute) ? 'prt-invalid' : undefined} title={invalid.includes(attribute) ? 'Deze kolom bestaat niet op de entiteit' : undefined}>
              {invalid.includes(attribute) ? `✗ ${attribute}` : attribute}
            </span>
          </span>
        ))}
      </>
    )
  }

  async function act(step: { id: string; name: string; active: boolean }, kind: 'state' | 'delete', nextActive?: boolean) {
    const path = kind === 'delete' ? '/api/prt/steps/delete' : '/api/prt/steps/state'
    const base = { connectionId, stepId: step.id, ...(kind === 'state' ? { active: nextActive } : {}) }
    setError('')
    setNotice('')
    try {
      const preview = await postPrt(path, { ...base, dryRun: true })
      const verb = kind === 'delete' ? 'verwijderen' : nextActive ? 'activeren' : 'deactiveren'
      let question = `Stap "${step.name}" ${verb}?`
      if (preview.production) question += '\n\nLET OP: dit is de PRODUCTIE-omgeving.'
      if (preview.plan?.noChange) {
        setNotice(`Stap "${step.name}" staat al zo.`)
        return
      }
      if (!window.confirm(question)) return
      if (preview.production && !window.confirm(`Laatste bevestiging: "${step.name}" ${verb} in PRODUCTIE?`)) return
      await postPrt(path, { ...base, dryRun: false, confirm: true, productionConfirmed: preview.production })
      setNotice(`Stap "${step.name}" is ${verb}.`)
      setReloadKey((key) => key + 1)
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    }
  }

  const visible = useMemo(() => {
    const query = search.trim().toLowerCase()
    if (!query) return steps
    return steps.filter((step) =>
      [step.assembly, step.pluginType, step.message, step.entity, step.name].some((value) => value.toLowerCase().includes(query)),
    )
  }, [steps, search])

  return (
    <section className="editor">
      <PrtProposals />
      <div className="editor-head">
        <h2>Plugin Registration</h2>
        <p className="meta">{steps.length} stappen</p>
      </div>
      <p className="hint">Elke wijziging toont eerst het plan. Pas na je bevestiging wordt er iets in Dataverse gewijzigd, en elke wijziging wordt gelogd.</p>
      <label className="field">
        <span>Zoeken op assembly, plug-in type, bericht of entiteit</span>
        <input type="search" value={search} onChange={(event) => setSearch(event.target.value)} />
      </label>
      {busy && <p className="meta">Registraties laden…</p>}
      {validating && <p className="meta">Filterkolommen controleren…</p>}
      {notice && <p className="notice" role="status">{notice}</p>}
      {error && <p className="notice error" role="alert">{error}</p>}
      {!busy && !error && (
        <div className="grid-wrap">
          <table className="grid">
            <thead>
              <tr>
                <th>Assembly</th>
                <th>Plug-in type</th>
                <th>Bericht</th>
                <th>Entiteit</th>
                <th>Fase</th>
                <th>Modus</th>
                <th>Rang</th>
                <th>Status</th>
                <th>Stapnaam</th>
                <th>Filterkolommen</th>
                <th>Acties</th>
              </tr>
            </thead>
            <tbody>
              {visible.map((step) => (
                <tr key={step.id}>
                  <td>{step.assembly}</td>
                  <td>{step.pluginType}</td>
                  <td>{step.message}</td>
                  <td>{step.entity}</td>
                  <td>{step.stage}</td>
                  <td>{step.mode}</td>
                  <td>{step.rank}</td>
                  <td>{step.status}</td>
                  <td>{step.name}</td>
                  <td>{filterCell(step)}</td>
                  <td className="prt-actions">
                    <button className="ghost small" onClick={() => void act(step, 'state', !step.active)}>
                      {step.active ? 'Deactiveren' : 'Activeren'}
                    </button>
                    <button className="ghost small danger" onClick={() => void act(step, 'delete')}>Verwijderen</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

