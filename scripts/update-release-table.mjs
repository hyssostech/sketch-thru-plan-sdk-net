#!/usr/bin/env node
/*
 * STP-2103. Re-pins the table of the first STP release that serves each contract method and event.
 *
 * The table lives next to the public contract in hyssostech/sketch-thru-plan-sdk-js (json-api/).
 * This SDK embeds a VERBATIM copy, which StpReleases reads, and records where it came from in
 * sketch-thru-plan-releases.pin.json: repo, path, commit, contract version and SHA-256 (LF line
 * endings). The tests check the embedded copy against that record, so a hand edit, or a copy
 * without a pin, fails.
 *
 * Usage: node scripts/update-release-table.mjs <commit-sha> [repoRoot]
 *   Pin a full 40-character commit of sketch-thru-plan-sdk-js that is on its main branch.
 */
import { createHash } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';

const REPO = 'hyssostech/sketch-thru-plan-sdk-js';
const TABLE = 'json-api/sketch-thru-plan-releases.json';

const [ref, root = '.'] = process.argv.slice(2);
if (!/^[0-9a-f]{40}$/.test(ref ?? '')) {
  console.error('usage: node scripts/update-release-table.mjs <40-character commit sha> [repoRoot]');
  process.exit(2);
}

const url = `https://raw.githubusercontent.com/${REPO}/${ref}/${TABLE}`;
const res = await fetch(url);
if (!res.ok) throw new Error(`${url}: HTTP ${res.status}`);
const text = (await res.text()).replace(/\r\n/g, '\n');
const contractVersion = JSON.parse(text).contract;

const dir = join(root, 'src', 'StpSDK.JsonRpc', 'Releases');
const pin = {
  repo: REPO,
  path: TABLE,
  ref,
  contractVersion,
  sha256: createHash('sha256').update(text, 'utf8').digest('hex'),
};
writeFileSync(join(dir, 'sketch-thru-plan-releases.json'), text);
writeFileSync(join(dir, 'sketch-thru-plan-releases.pin.json'), JSON.stringify(pin, null, 2) + '\n');
console.log(`pinned ${REPO}@${ref}: release table for contract ${contractVersion}`);
