import type { ConnectionInput, Highlight } from './api'

export const CONNECTION_PROFILES: { id: Highlight; label: string; color: string }[] = [
  { id: 'dev', label: 'Development', color: 'Groen' },
  { id: 'acc', label: 'Acceptance', color: 'Geel' },
  { id: 'test', label: 'Test', color: 'Blauw' },
  { id: 'production', label: 'Productie', color: 'Rood' },
]

export function applyConnectionProfile(connection: ConnectionInput, profileId: string): ConnectionInput {
  const profile = CONNECTION_PROFILES.find(item => item.id === profileId)
  return {
    ...connection,
    environment: profile?.id ?? 'custom',
    highlight: profile?.id ?? 'none',
    name: connection.name || profile?.label || '',
  }
}
