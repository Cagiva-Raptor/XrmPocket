export interface Action {
  type?: string | null
  name?: string | null
  messageName?: string | null
  entityName?: string | null
  pluginAssembly?: string | null
  pluginTypeName?: string | null
  stage?: number | null
  mode?: number | null
  rank?: number | null
  filteringAttributes?: string | null
  unsecureConfiguration?: string | null
  secureConfiguration?: string | null
  stepId?: string | null
  active?: boolean | null
  solutionUniqueName?: string | null
  version?: string | null
  managed?: boolean | null
  dllSha256?: string | null
  currentValue?: string | null
}

const STAGE: Record<number, string> = { 10: 'Pre-validatie', 20: 'Pre-operatie', 40: 'Post-operatie' }
const MODE: Record<number, string> = { 0: 'Synchroon', 1: 'Asynchroon' }

const ACTION_STYLE: Record<string, { label: string; icon: string; className: string }> = {
  create: { label: 'Aanmaken', icon: '＋', className: 'act-create' },
  state: { label: 'Activeren / deactiveren', icon: '⏯', className: 'act-state' },
  delete: { label: 'Verwijderen', icon: '✕', className: 'act-delete' },
  'solution-add-assembly': { label: 'Assembly aan solution', icon: '📦', className: 'act-solution' },
  'solution-version': { label: 'Solution-versie verhogen', icon: '🔢', className: 'act-solution' },
  'solution-export': { label: 'Solution exporteren', icon: '⬇', className: 'act-export' },
  'assembly-update': { label: 'Assembly-DLL controleren (geen wijziging)', icon: '🧩', className: 'act-solution' },
}

function Chip({ children, tone }: { children: React.ReactNode; tone?: 'muted' | 'accent' | 'warn' }) {
  return <span className={`prt-chip${tone ? ` chip-${tone}` : ''}`}>{children}</span>
}

function FlowNode({ label, value }: { label: string; value: string }) {
  return (
    <div className="prt-flow-node">
      <div className="prt-flow-label">{label}</div>
      <div className="prt-flow-value">{value}</div>
    </div>
  )
}

function ActionCard({ action, index, title }: { action: Action; index: number; title: string }) {
  const style = ACTION_STYLE[action.type ?? ''] ?? { label: action.type ?? 'Onbekend', icon: '?', className: 'act-other' }
  const hasSecure = action.secureConfiguration === '(verborgen)' || !!action.secureConfiguration
  const filters = (action.filteringAttributes ?? '').split(',').map((a) => a.trim()).filter(Boolean)

  if (action.type !== 'create') {
    const fields: { label: string; value: string }[] =
      action.type === 'state'
        ? [{ label: 'Stap', value: action.stepId ?? '' }, { label: 'Nieuwe status', value: action.active ? 'Actief' : 'Inactief' }]
        : action.type === 'solution-add-assembly'
          ? [{ label: 'Assembly', value: action.pluginAssembly ?? '-' }, { label: 'Solution', value: action.solutionUniqueName ?? '-' }]
          : action.type === 'solution-version'
            ? [{ label: 'Solution', value: action.solutionUniqueName ?? '-' }, { label: 'Nieuwe versie', value: action.version ?? '-' }]
            : action.type === 'solution-export'
              ? [{ label: 'Solution', value: action.solutionUniqueName ?? '-' }, { label: 'Type', value: action.managed ? 'Managed' : 'Unmanaged' }]
              : action.type === 'assembly-update'
                ? [{ label: 'Assembly', value: action.pluginAssembly ?? '-' }, { label: 'SHA256 (begin)', value: (action.dllSha256 ?? '').slice(0, 16) + '…' }]
                : [{ label: 'Stap', value: action.stepId ?? '' }]
    return (
      <div className={`prt-action ${style.className}`}>
        <div className="prt-action-head">
          <span className="prt-action-icon">{style.icon}</span>
          <span className="prt-action-index">{index + 1}</span>
          <strong>{style.label}</strong>
          <span className="prt-action-title">{title}</span>
        </div>
        <div className="prt-flow">
          {fields.map((field, i) => (
            <span key={field.label} style={{ display: 'contents' }}>
              {i > 0 && <span className="prt-arrow">→</span>}
              <FlowNode label={field.label} value={field.value} />
            </span>
          ))}
        </div>
      </div>
    )
  }

  return (
    <div className={`prt-action ${style.className}`}>
      <div className="prt-action-head">
        <span className="prt-action-icon">{style.icon}</span>
        <span className="prt-action-index">{index + 1}</span>
        <strong>{style.label}</strong>
        <span className="prt-action-title">{action.name}</span>
      </div>

      <div className="prt-flow">
        <FlowNode label="Bericht" value={action.messageName ?? '-'} />
        <span className="prt-arrow">→</span>
        <FlowNode label="Entiteit" value={action.entityName ?? 'geen'} />
        <span className="prt-arrow">→</span>
        <FlowNode label="Fase" value={`${STAGE[action.stage ?? 0] ?? action.stage} · ${MODE[action.mode ?? 0] ?? action.mode}`} />
        <span className="prt-arrow">→</span>
        <FlowNode label="Rang" value={String(action.rank ?? '-')} />
      </div>

      <div className="prt-row">
        <span className="prt-row-label">Plug-in</span>
        <Chip tone="accent">{action.pluginTypeName ?? '-'}</Chip>
        <Chip tone="muted">{action.pluginAssembly ?? '-'}</Chip>
      </div>

      <div className="prt-row">
        <span className="prt-row-label">Filterkolommen</span>
        {filters.length === 0 ? <Chip tone="muted">geen (alle kolommen)</Chip> : filters.map((f) => <Chip key={f}>{f}</Chip>)}
      </div>

      <div className="prt-config">
        <div className="prt-config-box">
          <div className="prt-row-label">Unsecure configuratie</div>
          <code>{action.unsecureConfiguration || 'leeg'}</code>
        </div>
        <div className="prt-config-box">
          <div className="prt-row-label">Secure configuratie</div>
          {hasSecure ? <Chip tone="warn">ingesteld, waarde verborgen</Chip> : <Chip tone="muted">leeg</Chip>}
        </div>
      </div>
    </div>
  )
}

export function ProposalPreview({ actions, production, title }: { actions: Action[]; production: boolean; title: string }) {
  const counts = actions.reduce<Record<string, number>>((acc, a) => {
    const key = a.type ?? 'other'
    acc[key] = (acc[key] ?? 0) + 1
    return acc
  }, {})

  return (
    <div className="prt-preview">
      <div className="prt-summary">
        {Object.entries(counts).map(([type, count]) => (
          <span key={type} className={`prt-summary-item ${(ACTION_STYLE[type] ?? { className: 'act-other' }).className}`}>
            {(ACTION_STYLE[type] ?? { icon: '?' }).icon} {count} × {(ACTION_STYLE[type] ?? { label: type }).label.toLowerCase()}
          </span>
        ))}
        {production && <span className="prt-summary-item act-delete">PRODUCTIE</span>}
      </div>
      {actions.map((action, index) => (
        <ActionCard key={index} action={action} index={index} title={title} />
      ))}
    </div>
  )
}
