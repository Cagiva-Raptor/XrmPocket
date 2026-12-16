import assert from 'node:assert/strict'
import test from 'node:test'
import { applyConnectionProfile, CONNECTION_PROFILES } from '../src/connectionProfiles.ts'

const original = {
  id: 'existing', name: 'SAV-PRD', kind: 'dataverse' as const, authType: 'app-only',
  environment: 'production', highlight: 'production' as const,
  url: 'https://example.crm4.dynamics.com/', clientId: 'client-id', tenantId: 'tenant-id', timeoutSeconds: 120,
}

test('profile changes only category and color on an existing connection', () => {
  const updated = applyConnectionProfile(original, 'acc')
  assert.equal(updated.environment, 'acc')
  assert.equal(updated.highlight, 'acc')
  assert.equal(updated.url, original.url)
  assert.equal(updated.name, original.name)
  assert.equal(updated.clientId, original.clientId)
  assert.equal(updated.tenantId, original.tenantId)
  assert.equal(updated.authType, original.authType)
  assert.equal(original.highlight, 'production')
})

test('the four profile names and default colors match the requested presets', () => {
  assert.deepEqual(CONNECTION_PROFILES.map(profile => [profile.label, profile.color]), [
    ['Development', 'Groen'], ['Acceptance', 'Geel'], ['Test', 'Blauw'], ['Productie', 'Rood'],
  ])
})

test('new connection gets a profile name only if its name is empty', () => {
  assert.equal(applyConnectionProfile({ ...original, name: '', url: '' }, 'dev').name, 'Development')
  assert.equal(applyConnectionProfile({ ...original, name: '', url: '' }, 'dev').url, '')
})
