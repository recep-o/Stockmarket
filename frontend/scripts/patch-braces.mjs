// Temporary mitigation for GHSA-vfj7-8cjw-p6xm until a fixed braces release exists.
// Fail closed if upstream source changes; never silently patch an unknown version.
import fs from 'node:fs';
import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import crypto from 'node:crypto';
if ((process.env.npm_config_omit || '').split(/\s+/).includes('dev')) process.exit(0);
const path = fileURLToPath(import.meta.resolve('braces/lib/parse.js'));
const original = fs.readFileSync(path, 'utf8');
const marker = 'BIST_GHSA_vfj7_DEPTH_LIMIT';
if (!original.includes(marker)) {
  const hash = crypto.createHash('sha256').update(original).digest('hex');
  if (hash !== 'e572166565f15fa6ad9865ae49d678218e32aabfd1b3720f6d0d43d39800d310') {
    throw new Error('Unexpected braces parser source. Review upstream advisory before changing the patch.');
  }
  fs.writeFileSync(path, original.replaceAll('      stack.push(block);',
    `      // ${marker}: bound recursive stringify/compile/expand depth.\n      if (stack.length >= 128) throw new SyntaxError('Pattern nesting exceeds 128 levels');\n      stack.push(block);`));
}
const { default: braces } = await import('braces');
assert.deepEqual(braces.expand('file{1..3}.{js,ts}'), ['file1.js', 'file1.ts', 'file2.js', 'file2.ts', 'file3.js', 'file3.ts']);
for (const [left, right] of [['{', '}'], ['(', ')']]) {
  assert.throws(() => braces(left.repeat(10000) + 'a,b' + right.repeat(10000)), SyntaxError);
}
console.log('braces nesting limit installed and verified (upstream audit advisory remains open).');
