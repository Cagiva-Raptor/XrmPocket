import { forwardRef, useEffect, useImperativeHandle, useRef } from 'react'
import { autocompletion, completionKeymap, type CompletionContext } from '@codemirror/autocomplete'
import { fetchEntities, fetchEntityMetadata, type ToolEntity } from './api'
import { defaultKeymap, history, historyKeymap, indentWithTab } from '@codemirror/commands'
import { defaultHighlightStyle, syntaxHighlighting, syntaxTree } from '@codemirror/language'
import { sql } from '@codemirror/lang-sql'
import { Compartment, EditorState, StateEffect, StateField, type Extension, type Range } from '@codemirror/state'
import { Decoration, EditorView, WidgetType, highlightActiveLineGutter, keymap, lineNumbers, type DecorationSet } from '@codemirror/view'
import { oneDark } from '@codemirror/theme-one-dark'
import { vim } from '@replit/codemirror-vim'
import { executionText, sqlErrorRange, type SqlExecution } from './sqlErrorLocation'
import { declaredVariables } from './sqlVariables'

const errorHighlight = StateEffect.define<{ from: number; to: number; message: string } | null>()
const errorDecorations = StateField.define<DecorationSet>({
  create: () => Decoration.none,
  update(decorations, transaction) {
    if (transaction.docChanged) return Decoration.none
    for (const effect of transaction.effects) {
      if (!effect.is(errorHighlight)) continue
      if (!effect.value) return Decoration.none
      const { from, to, message } = effect.value
      const lineFrom = transaction.state.doc.lineAt(from).from
      const ranges = [Decoration.line({ class: 'sql-error-line', attributes: { title: message } }).range(lineFrom)]
      if (to > from) ranges.push(Decoration.mark({ class: 'sql-error-token', attributes: { title: message } }).range(from, to))
      return Decoration.set(ranges, true)
    }
    return decorations
  },
  provide: field => EditorView.decorations.from(field),
})

class LikeBracketFix extends WidgetType {
  readonly pos: number

  constructor(pos: number) {
    super()
    this.pos = pos
  }

  eq(other: LikeBracketFix) {
    return other.pos === this.pos
  }

  toDOM(view: EditorView) {
    const button = document.createElement('button')
    button.type = 'button'
    button.className = 'sql-like-fix'
    button.textContent = 'Escape naar [[]'
    button.title = 'Maak deze [ letterlijk'
    button.onmousedown = (event) => event.preventDefault()
    button.onclick = () => view.dispatch({ changes: { from: this.pos, to: this.pos + 1, insert: '[[]' } })
    return button
  }

  ignoreEvent() {
    return true
  }
}

function likeBracketDecorations(text: string): DecorationSet {
  const ranges: Range<Decoration>[] = []
  for (const match of text.matchAll(/LIKE\s*'((?:[^']|'')*)'/gi)) {
    const literalStart = match.index + match[0].indexOf("'") + 1
    const content = match[1]
    for (let i = 0; i < content.length; i++) {
      if (content[i] !== '[' || content.indexOf(']', i + 1) !== -1) continue
      const pos = literalStart + i
      ranges.push(Decoration.mark({
        class: 'sql-like-bracket',
        attributes: { title: "Een '[' zonder ']' wordt in SQL als tekenset gelezen. Gebruik [[] voor een letterlijke [." },
      }).range(pos, pos + 1))
      ranges.push(Decoration.widget({ widget: new LikeBracketFix(pos), side: 1 }).range(pos + 1))
    }
  }
  return Decoration.set(ranges, true)
}

const likeBracketWarnings = StateField.define<DecorationSet>({
  create: (state) => likeBracketDecorations(state.doc.toString()),
  update: (decorations, transaction) => (transaction.docChanged ? likeBracketDecorations(transaction.state.doc.toString()) : decorations),
  provide: field => EditorView.decorations.from(field),
})

export interface SqlEditorHandle {
  getSelectedText: () => string
  insertText: (text: string) => void
  focus: () => void
  getExecution: () => SqlExecution
  clearError: () => void
  showError: (error: { line?: number | null; column?: number | null; message: string }, execution: SqlExecution) => void
}

interface Props {
  value: string
  onChange: (value: string) => void
  onRun: () => void
  vimMode: boolean
  dark: boolean
  connectionId: string | null
}

function themeExtension(dark: boolean): Extension {
  return dark ? oneDark : syntaxHighlighting(defaultHighlightStyle, { fallback: true })
}

function schemaExtension(tableEntities: ToolEntity[], tableColumns: Map<string, string[]>, text: string): Extension {
  const schema: Record<string, string[]> = {}
  for (const entity of tableEntities) schema[entity.logicalName] = []
  for (const [table, fields] of tableColumns) schema[table] = fields

  const matches = text.matchAll(/\b(?:from|join|update|into)\s+([a-zA-Z_][\w]*)(?:\s+(?:as\s+)?([a-zA-Z_][\w]*))?/gi)
  for (const match of matches) {
    const table = match[1].toLowerCase()
    const alias = match[2]?.toLowerCase()
    if (alias && tableColumns.has(table) && !['on', 'where', 'join', 'left', 'inner', 'right', 'outer'].includes(alias))
      schema[alias] = tableColumns.get(table) ?? []
  }
  const activeTables = [...new Set([...text.matchAll(/\b(?:from|join|update|into)\s+([a-zA-Z_][\w]*)/gi)]
    .map((match) => match[1].toLowerCase()))]
  const support = sql({ schema, defaultTable: activeTables[0], upperCaseKeywords: true })
  const completeVariables = (context: CompletionContext) => {
    const word = context.matchBefore(/@?\w*/)
    if (!word || (!context.explicit && word.from === word.to)) return null
    if (/String|Comment/.test(syntaxTree(context.state).resolveInner(context.pos, -1).name)) return null
    const variables = declaredVariables(context.state.doc.toString())
    if (variables.length === 0) return null
    return {
      from: word.from,
      options: variables.map(variable => ({
        label: variable.name,
        type: 'variable',
        detail: variable.value ? `${variable.type} = ${variable.value}` : variable.type,
        boost: 10,
      })),
      validFor: /^@?\w*$/,
    }
  }
  const variableSource = support.language.data.of({ autocomplete: completeVariables })
  if (activeTables.length < 2) return [support, variableSource]

  // Unqualified fields from all joined tables, not just the default table.
  const fields = new Map<string, string[]>()
  for (const table of activeTables) {
    for (const field of tableColumns.get(table) ?? []) {
      const tables = fields.get(field) ?? []
      tables.push(table)
      fields.set(field, tables)
    }
  }
  const completeFields = (context: CompletionContext) => {
    const word = context.matchBefore(/\w*/)
    if (!word || (!context.explicit && word.from === word.to)) return null
    const before = context.state.sliceDoc(0, word.from)
    if (/\.\s*$/.test(before) || /\b(?:FROM|JOIN|UPDATE|INTO)\s*$/i.test(before)) return null
    if (/String|Comment/.test(syntaxTree(context.state).resolveInner(context.pos, -1).name)) return null
    return {
      from: word.from,
      options: [...fields].map(([label, tables]) => ({ label, type: 'property', detail: tables.join(', '), boost: 1 })),
      validFor: /^\w*$/,
    }
  }
  return [support, variableSource, support.language.data.of({ autocomplete: completeFields })]
}

export const SqlEditor = forwardRef<SqlEditorHandle, Props>(function SqlEditor({ value, onChange, onRun, vimMode, dark, connectionId }, ref) {
  const host = useRef<HTMLDivElement>(null)
  const view = useRef<EditorView | null>(null)
  const vimCompartment = useRef(new Compartment())
  const themeCompartment = useRef(new Compartment())
  const sqlCompartment = useRef(new Compartment())
  const entities = useRef<ToolEntity[]>([])
  const columns = useRef(new Map<string, string[]>())
  const loadingEntities = useRef(new Set<string>())
  const connectionGeneration = useRef(0)
  const onChangeRef = useRef(onChange)
  const onRunRef = useRef(onRun)

  onChangeRef.current = onChange
  onRunRef.current = onRun

  useEffect(() => {
    if (!host.current) return

    const editor = new EditorView({
      parent: host.current,
      state: EditorState.create({
        doc: value,
        extensions: [
          vimCompartment.current.of(vimMode ? vim() : []),
          lineNumbers(),
          highlightActiveLineGutter(),
          history(),
          errorDecorations,
          likeBracketWarnings,
          keymap.of([
            {
              key: 'Mod-Enter',
              run: () => {
                onRunRef.current()
                return true
              },
            },
            indentWithTab,
            ...defaultKeymap,
            ...historyKeymap,
            ...completionKeymap,
          ]),
          sqlCompartment.current.of(schemaExtension([], new Map(), value)),
          autocompletion({ activateOnTyping: true }),
          themeCompartment.current.of(themeExtension(dark)),
          EditorView.lineWrapping,
          EditorView.theme({
            '&': { fontSize: '14px', borderRadius: '12px', height: '100%' },
            '.cm-scroller': { fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace', lineHeight: '1.55' },
          }),
          EditorView.updateListener.of((update) => {
            if (update.docChanged) onChangeRef.current(update.state.doc.toString())
          }),
        ],
      }),
    })

    view.current = editor

    return () => {
      editor.destroy()
      view.current = null
    }
    // De editor wordt één keer aangemaakt; waarden worden hieronder bijgehouden.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    const editor = view.current
    if (!editor || editor.state.doc.toString() === value) return

    editor.dispatch({ changes: { from: 0, to: editor.state.doc.length, insert: value } })
  }, [value])

  useEffect(() => {
    entities.current = []
    connectionGeneration.current++
    columns.current = new Map()
    loadingEntities.current = new Set()
    view.current?.dispatch({ effects: sqlCompartment.current.reconfigure(schemaExtension([], columns.current, value)) })
    if (!connectionId) return
    let alive = true
    void fetchEntities(connectionId)
      .then((response) => {
        if (!alive) return
        entities.current = response.entities
        view.current?.dispatch({ effects: sqlCompartment.current.reconfigure(schemaExtension(entities.current, columns.current, view.current.state.doc.toString())) })
      })
      .catch(() => {})
    return () => { alive = false }
  }, [connectionId])

  useEffect(() => {
    if (!connectionId) return
    const generation = connectionGeneration.current
    const connectionColumns = columns.current
    const connectionLoading = loadingEntities.current
    const tableNames = [...value.matchAll(/\b(?:from|join|update|into)\s+([a-zA-Z_][\w]*)/gi)].map((match) => match[1].toLowerCase())
    const missing = [...new Set(tableNames)].filter((table) => !columns.current.has(table) && !loadingEntities.current.has(table))
    if (missing.length === 0) {
      view.current?.dispatch({ effects: sqlCompartment.current.reconfigure(schemaExtension(entities.current, columns.current, value)) })
      return
    }
    for (const table of missing) loadingEntities.current.add(table)
    void Promise.all(
      missing.map(async (table) => {
        try {
          const response = await fetchEntityMetadata(connectionId, table)
          if (generation === connectionGeneration.current) connectionColumns.set(table, response.attributes.map((attribute) => attribute.logicalName))
        } catch {
          connectionLoading.delete(table)
        }
      }),
    ).then(() => {
      for (const table of missing) connectionLoading.delete(table)
      if (generation === connectionGeneration.current) view.current?.dispatch({ effects: sqlCompartment.current.reconfigure(schemaExtension(entities.current, columns.current, view.current.state.doc.toString())) })
    })
  }, [connectionId, value])

  useEffect(() => {
    view.current?.dispatch({ effects: vimCompartment.current.reconfigure(vimMode ? vim() : []) })
  }, [vimMode])

  useEffect(() => {
    view.current?.dispatch({ effects: themeCompartment.current.reconfigure(themeExtension(dark)) })
  }, [dark])

  useImperativeHandle(
    ref,
    () => ({
      getSelectedText: () => {
        const editor = view.current
        if (!editor) return ''
        const range = editor.state.selection.main
        return editor.state.sliceDoc(range.from, range.to)
      },
      focus: () => view.current?.focus(),
      getExecution: () => {
        const editor = view.current
        if (!editor) return executionText('', 0, 0)
        const range = editor.state.selection.main
        return executionText(editor.state.doc.toString(), range.from, range.to)
      },
      clearError: () => view.current?.dispatch({ effects: errorHighlight.of(null) }),
      showError: (error, execution) => {
        const editor = view.current
        if (!editor || editor.state.doc.toString() !== execution.document || error.line == null) return
        const range = sqlErrorRange(execution, error.line, error.column)
        if (!range) return
        editor.dispatch({
          selection: { anchor: range.from },
          effects: [errorHighlight.of({ ...range, message: error.message }), EditorView.scrollIntoView(range.from, { y: 'center' })],
        })
        editor.focus()
        host.current?.scrollIntoView({ block: 'nearest' })
      },
      insertText: (text: string) => {
        const editor = view.current
        if (!editor) return
        editor.dispatch(editor.state.replaceSelection(text))
        editor.focus()
      },
    }),
    [],
  )

  return <div ref={host} className="sql-codemirror" />
})
