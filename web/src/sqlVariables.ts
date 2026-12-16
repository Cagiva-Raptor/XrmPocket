export interface SqlVariable {
  name: string
  type: string
  value: string | null
}

export function declaredVariables(sql: string): SqlVariable[] {
  const variables: SqlVariable[] = []
  const pattern = /DECLARE\s+@(\w+)\s+(?:AS\s+)?(\w+(?:\s*\([^)]*\))?)(?:\s*=\s*([^;\n]+?))?\s*(?:;|\n|$)/gi
  for (const match of sql.matchAll(pattern)) {
    const value = match[3]?.replace(/--.*$/, '').trim() ?? null
    variables.push({ name: `@${match[1]}`, type: match[2].replace(/\s+/g, ' ').toUpperCase(), value: value || null })
  }
  return variables
}
