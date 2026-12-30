#!/usr/bin/env node
/*
 * STP-2103. Re-pins what the filter classes share with the JavaScript SDK: the attributes and slots a filter
 * can test, the names of the phase colours, the sentences the classes give, and the conformance cases both SDKs
 * are checked with.
 *
 * All three live in hyssostech/sketch-thru-plan-sdk-js. This script fetches them at one commit and writes
 *   src/StpSDK.JsonRpc/Filters/stp-filter-table.json    the attributes, slots and phase colours, embedded
 *   src/StpSDK.JsonRpc/Filters/stp-filter-texts.json    the sentences by name, {0} and {1} for what goes in them, embedded
 *   tests/StpSDK.Tests/TestData/Filters/stp-filter-conformance.json    the cases, verbatim
 * and records in Filters/stp-filter.pin.json where they came from and the SHA-256 of each (LF line endings).
 * The tests check the files against that record and the classes against the files, so a hand edit fails, and
 * so does a sentence that sdk-js adds or removes.
 *
 * Usage: node scripts/update-filter-tables.mjs <commit-sha> [repoRoot]      (Node 22.18 or newer: it reads .ts)
 *   Pin a full 40-character commit of sketch-thru-plan-sdk-js that is on its main branch.
 */
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const REPO = 'hyssostech/sketch-thru-plan-sdk-js';
const TABLE = 'src/filters/stpfiltertable.ts';
const TEXTS = 'src/filters/stpfiltertexts.ts';
const CASES = 'test/fixtures/stp-filter-conformance.json';

const [ref, root = '.'] = process.argv.slice(2);
if (!/^[0-9a-f]{40}$/.test(ref ?? '')) {
  console.error('usage: node scripts/update-filter-tables.mjs <40-character commit sha> [repoRoot]');
  process.exit(2);
}

const sha256 = (text) => createHash('sha256').update(text, 'utf8').digest('hex');
const source = {};
for (const path of [TABLE, TEXTS, CASES]) {
  const url = `https://raw.githubusercontent.com/${REPO}/${ref}/${path}`;
  const res = await fetch(url);
  if (!res.ok) throw new Error(`${url}: HTTP ${res.status}`);
  source[path] = (await res.text()).replace(/\r\n/g, '\n');
}

// The two .ts files hold data only; Node strips their types and hands over the values.
const temp = mkdtempSync(join(tmpdir(), 'stp-filter-'));
const load = async (path, name) => {
  const file = join(temp, path.split('/').pop());
  writeFileSync(file, source[path]);
  return (await import(pathToFileURL(file).href))[name];
};
let table, texts;
try {
  table = await load(TABLE, 'STP_FILTER_TABLE');
  texts = await load(TEXTS, 'FILTER_TEXTS');
} finally {
  rmSync(temp, { recursive: true });
}

// A sentence with something in it is a function: called with {0} and {1}, it gives its template.
const templates = {};
for (const [name, text] of Object.entries(texts)) {
  if (typeof text === 'string') templates[name] = text;
  else templates[name] = name === 'namesPlanIds' ? text(['{0}']) : text('{0}', '{1}');
  for (let i = 0; i < (typeof text === 'string' ? 0 : text.length); i++)
    if (!templates[name].includes(`{${i}}`)) throw new Error(`${name} does not show its argument ${i}`);
}

const lines = (items) => items.map((item) => `    ${JSON.stringify(item)}`).join(',\n');
const written = {
  'src/StpSDK.JsonRpc/Filters/stp-filter-table.json':
    `{\n  "attributes": [\n${lines(table.attributes)}\n  ],\n  "slots": [\n${lines(table.slots)}\n  ],\n  "phaseColors": ${JSON.stringify(table.phaseColors)}\n}\n`,
  'src/StpSDK.JsonRpc/Filters/stp-filter-texts.json': JSON.stringify(templates, null, 2) + '\n',
  'tests/StpSDK.Tests/TestData/Filters/stp-filter-conformance.json': source[CASES],
};
const pin = {
  repo: REPO,
  ref,
  sources: Object.fromEntries(Object.entries(source).map(([path, text]) => [path, sha256(text)])),
  files: Object.fromEntries(Object.entries(written).map(([path, text]) => [path.split('/').pop(), sha256(text)])),
};
mkdirSync(join(root, 'src/StpSDK.JsonRpc/Filters'), { recursive: true });
mkdirSync(join(root, 'tests/StpSDK.Tests/TestData/Filters'), { recursive: true });
for (const [path, text] of Object.entries(written)) writeFileSync(join(root, path), text);
writeFileSync(join(root, 'src/StpSDK.JsonRpc/Filters/stp-filter.pin.json'), JSON.stringify(pin, null, 2) + '\n');
console.log(
  `pinned ${REPO}@${ref}: ${table.attributes.length} attributes, ${table.slots.length} slots, ${Object.keys(templates).length} texts`
);
