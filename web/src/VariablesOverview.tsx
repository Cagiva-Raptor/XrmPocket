import { declaredVariables } from './sqlVariables'

export function VariablesOverview({ sql }: { sql: string }) {
  const variables = declaredVariables(sql)
  if (variables.length === 0) return null

  return (
    <details className="sql-variables" open>
      <summary>Variabelen ({variables.length})</summary>
      <table className="grid">
        <thead>
          <tr>
            <th>Naam</th>
            <th>Type</th>
            <th>Startwaarde</th>
          </tr>
        </thead>
        <tbody>
          {variables.map((variable) => (
            <tr key={variable.name}>
              <td>{variable.name}</td>
              <td className="meta">{variable.type}</td>
              <td>{variable.value ?? <span className="meta">NULL</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </details>
  )
}
