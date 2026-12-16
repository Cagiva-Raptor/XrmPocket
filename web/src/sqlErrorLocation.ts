export interface SqlExecution {
  sql: string
  from: number
  document: string
}

export function executionText(document: string, from: number, to: number): SqlExecution {
  const selected = document.slice(from, to)
  const hasSelection = selected.trim().length > 0
  const input = hasSelection ? selected : document
  return {
    sql: input.trim(),
    from: (hasSelection ? from : 0) + input.length - input.trimStart().length,
    document,
  }
}

export function sqlErrorRange(execution: SqlExecution, line: number, column?: number | null) {
  if (!Number.isInteger(line) || line < 1) return null
  const lines = execution.sql.split('\n')
  if (line > lines.length) return null
  const lineStart = execution.from + lines.slice(0, line - 1).reduce((length, text) => length + text.length + 1, 0)
  const text = lines[line - 1]
  const offset = column == null ? 0 : Math.min(text.length, Math.max(0, column - 1))
  const from = lineStart + offset
  const token = text.slice(offset).match(/^[\w$@]+/)?.[0]
  const to = column == null ? from : from + (token?.length ?? (offset < text.length ? 1 : 0))
  return { from, to }
}

export function withEditorPosition<T extends { line?: number | null; column?: number | null }>(error: T, execution: SqlExecution): T {
  if (error.line == null) return error
  const range = sqlErrorRange(execution, error.line, error.column)
  if (!range) return error
  const before = execution.document.slice(0, range.from)
  return {
    ...error,
    line: before.split('\n').length,
    column: error.column == null ? error.column : range.from - before.lastIndexOf('\n'),
  }
}
