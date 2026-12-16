import { useEffect, useState } from 'react'
import { createUser, deleteUser, listUsers, updateUser, type AppUserInfo } from './api'

const PERMISSIONS: Array<{ key: string; label: string }> = [
  { key: 'admin', label: 'Beheerder (alles + gebruikersbeheer)' },
  { key: 'sql-read', label: 'SQL lezen' },
  { key: 'sql-write', label: 'SQL schrijven / SQL-functies opslaan' },
  { key: 'fetchxml', label: 'FetchXML Builder' },
  { key: 'ribbon', label: 'Ribbon (alleen lezen)' },
  { key: 'transporter', label: 'Data Transporter' },
  { key: 'security', label: 'User Security' },
  { key: 'ai', label: 'AI-assistent' },
  { key: 'prt', label: 'PRT: approvals aanmaken (voorstellen indienen, geen uitvoering)' },
  { key: 'prt-approve', label: 'PRT: approvals goedkeuren en uitvoeren (alleen beheer)' },
]

export function UserAdmin({ currentUser }: { currentUser: string | null }) {
  const [users, setUsers] = useState<AppUserInfo[]>([])
  const [selected, setSelected] = useState<string | null>(null)
  const [creating, setCreating] = useState(false)
  const [resetOpen, setResetOpen] = useState(false)
  const [resetPassword, setResetPassword] = useState('')
  const [newName, setNewName] = useState('')
  const [password, setPassword] = useState('')
  const [permissions, setPermissions] = useState<string[]>(['sql-read'])
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const current = creating ? null : users.find((user) => user.username === selected) ?? null

  async function refresh() {
    try {
      const list = (await listUsers()).users
      setUsers(list)
      setSelected((existing) => (existing && list.some((user) => user.username === existing) ? existing : list[0]?.username ?? null))
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    }
  }

  useEffect(() => {
    void refresh()
  }, [])

  useEffect(() => {
    if (current) {
      setPermissions(current.permissions)
    }
  }, [current?.username, current?.permissions.join(',')])

  async function run(action: () => Promise<unknown>, success: string) {
    setBusy(true)
    setError('')
    setMessage('')
    try {
      await action()
      setMessage(success)
      await refresh()
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }

  function startNew() {
    setCreating(true)
    setNewName('')
    setPassword('')
    setPermissions(['sql-read'])
    setMessage('')
    setError('')
  }

  function togglePermission(key: string) {
    const next = permissions.includes(key) ? permissions.filter((permission) => permission !== key) : [...permissions, key]
    if (creating) {
      setPermissions(next)
      return
    }
    if (!current) return
    void run(() => updateUser(current.username, { permissions: next }), `Rechten van ${current.username} bijgewerkt.`)
  }

  const formDisabled = busy || (!creating && !current)

  return (
    <div className="user-admin">
      <div className="user-admin-head">
        <label className="field">
          <span>Gebruiker</span>
          <select
            value={creating ? '' : selected ?? ''}
            disabled={busy || creating || users.length === 0}
            onChange={(event) => setSelected(event.target.value)}
          >
            {creating && <option value="">Nieuwe gebruiker</option>}
            {users.map((user) => (
              <option key={user.username} value={user.username}>
                {user.username}{user.enabled ? '' : ' (uitgeschakeld)'}
              </option>
            ))}
          </select>
        </label>
        {!creating && (
          <button className="ghost small" disabled={busy} onClick={startNew} title="Nieuwe gebruiker" aria-label="Nieuwe gebruiker">+</button>
        )}
      </div>

      <div className="user-admin-card">
        {creating ? (
          <label className="field"><span>Gebruikersnaam</span><input value={newName} disabled={busy} onChange={(event) => setNewName(event.target.value)} /></label>
        ) : (
          <p className="hint">Gebruikersnaam: <strong>{current?.username ?? '-'}</strong></p>
        )}

        {creating && (
          <label className="field user-admin-password">
            <span>Wachtwoord (min. 12 tekens)</span>
            <input type="password" autoComplete="new-password" value={password} disabled={busy} onChange={(event) => setPassword(event.target.value)} />
          </label>
        )}

        {!creating && current && (
          <label className="field field-inline">
            <input
              type="checkbox"
              checked={current.enabled}
              disabled={busy || current.username === currentUser}
              onChange={(event) => void run(() => updateUser(current.username, { enabled: event.target.checked }), `${current.username} ${event.target.checked ? 'ingeschakeld' : 'uitgeschakeld'}.`)}
            />
            <span>Actief</span>
          </label>
        )}

        <div className="user-admin-perms">
          {PERMISSIONS.map((permission) => (
            <label key={permission.key} className="field field-inline">
              <input
                type="checkbox"
                checked={permissions.includes(permission.key)}
                disabled={formDisabled || (permission.key === 'admin' && !creating && current?.username === currentUser)}
                onChange={() => togglePermission(permission.key)}
              />
              <span>{permission.label}</span>
            </label>
          ))}
        </div>

        <div className="user-admin-actions">
          {creating ? (
            <>
              <button
                className="run"
                disabled={busy || !newName.trim() || password.length < 12}
                onClick={() => void run(async () => {
                  await createUser({ username: newName.trim(), password, permissions })
                  setCreating(false)
                  setSelected(newName.trim())
                }, 'Gebruiker aangemaakt.')}
              >
                Aanmaken
              </button>
              <button className="ghost small" disabled={busy} onClick={() => setCreating(false)}>Annuleren</button>
            </>
          ) : (
            <>
              <button
                className="ghost small"
                disabled={busy || !current}
                onClick={() => { setResetPassword(''); setResetOpen(true) }}
              >
                Wachtwoord wijzigen
              </button>
              <button
                className="ghost small"
                disabled={busy || !current || current.username === currentUser}
                onClick={() => {
                  if (current && window.confirm(`Gebruiker ${current.username} verwijderen?`)) void run(() => deleteUser(current.username), `${current.username} verwijderd.`)
                }}
              >
                Verwijderen
              </button>
            </>
          )}
        </div>
      </div>

      {resetOpen && current && (
        <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Wachtwoord wijzigen">
          <div className="modal user-admin-dialog">
            <div className="modal-head">
              <h2>Wachtwoord wijzigen: {current.username}</h2>
              <button className="ghost small" onClick={() => setResetOpen(false)}>Sluiten</button>
            </div>
            <div className="modal-body">
              <label className="field user-admin-password">
                <span>Nieuw wachtwoord (min. 12 tekens)</span>
                <input type="password" autoComplete="new-password" autoFocus value={resetPassword} disabled={busy} onChange={(event) => setResetPassword(event.target.value)} />
              </label>
              <div className="user-admin-actions">
                <button
                  className="run small"
                  disabled={busy || resetPassword.length < 12}
                  onClick={() => void run(async () => {
                    await updateUser(current.username, { password: resetPassword })
                    setResetPassword('')
                    setResetOpen(false)
                  }, `Wachtwoord van ${current.username} gewijzigd.`)}
                >
                  Opslaan
                </button>
                <button className="ghost small" onClick={() => setResetOpen(false)}>Annuleren</button>
              </div>
            </div>
          </div>
        </div>
      )}

      {message && <p className="notice" role="status">{message}</p>}
      {error && <p className="notice error" role="alert">{error}</p>}
    </div>
  )
}
