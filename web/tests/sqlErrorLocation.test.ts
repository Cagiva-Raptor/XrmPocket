import assert from 'node:assert/strict'
import test from 'node:test'
import { executionText, sqlErrorRange, withEditorPosition } from '../src/sqlErrorLocation.ts'

test('points to the reported field in a multiline script', () => {
  const document = 'SELECT *\nFROM audit\nWHERE objecttypecode = 1;'
  const execution = executionText(document, 0, 0)
  const range = sqlErrorRange(execution, 3, 7)!
  assert.equal(document.slice(range.from, range.to), 'objecttypecode')
})

test('accounts for leading whitespace trimmed before execution', () => {
  const document = '\n  SELECT wrong;  '
  const range = sqlErrorRange(executionText(document, 0, 0), 1, 8)!
  assert.equal(document.slice(range.from, range.to), 'wrong')
})

test('maps selected SQL back to the full editor document', () => {
  const document = 'SELECT 1;\n\n  SELECT wrong\nFROM account;\n'
  const from = document.indexOf('  SELECT')
  const execution = executionText(document, from, document.length)
  const range = sqlErrorRange(execution, 1, 8)!
  assert.equal(range.from, document.indexOf('wrong'))
  assert.equal(document.slice(range.from, range.to), 'wrong')
})

test('line-only errors point at the start of that line', () => {
  const document = 'SELECT 1;\nSELECT 2;'
  const range = sqlErrorRange(executionText(document, 0, 0), 2)!
  assert.equal(range.from, document.indexOf('SELECT 2'))
  assert.equal(range.from, range.to)
})

test('invalid lines are ignored and columns are clamped', () => {
  const execution = executionText('SELECT 1;', 0, 0)
  assert.equal(sqlErrorRange(execution, 0, 1), null)
  assert.equal(sqlErrorRange(execution, 2, 1), null)
  assert.equal(sqlErrorRange(execution, 1, 100)?.from, execution.sql.length)
})

test('displays line 21 for an error on line 1 of selected lines 21 and 22', () => {
  const document = 'SELECT 1;\n'.repeat(20) + 'SELECT TOP 20 *\nFROM audit;'
  const from = document.indexOf('SELECT TOP')
  const execution = executionText(document, from, document.length)
  assert.deepEqual(withEditorPosition({ line: 1, column: null }, execution), { line: 21, column: null })
})

test('converts displayed columns when the selection starts midway through a line', () => {
  const document = '  SELECT wrong;'
  const execution = executionText(document, 2, document.length)
  assert.deepEqual(withEditorPosition({ line: 1, column: 8 }, execution), { line: 1, column: 10 })
})
