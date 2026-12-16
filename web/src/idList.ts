/** Zet een lijst waarden (GUID's, customernummers, ...) om naar SQL-strings, per regel. */
export function formatIdList(input: string): { text: string; count: number; nonGuid: string[] } {
  const tokens = input
    .split(/[\s,;]+/)
    .map((token) => token.trim().replace(/^['"]+|['"]+$/g, ''))
    .filter((token) => token.length > 0)

  const nonGuid = tokens.filter((token) => !GUID_PATTERN.test(token))
  const text = tokens
    .map((token, index) => `'${token.replace(/'/g, "''")}'${index < tokens.length - 1 ? ',' : ''}`)
    .join('\n')

  return { text, count: tokens.length, nonGuid }
}

const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
