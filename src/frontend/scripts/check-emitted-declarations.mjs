#!/usr/bin/env node
// Fails when compiler-emitted declarations sit next to package sources.
//
// svelte-package keeps an existing `foo.d.ts` beside `foo.ts` (or `Foo.svelte.d.ts` beside
// `Foo.svelte`) instead of generating one ("Using ... instead of generated .d.ts file"). A one-off
// `tsc` run once left 75 such files in packages/*/src. They are git-ignored, so nothing showed them,
// and every local and Docker build shipped those old declarations in dist. A hand-written
// declaration with no source of the same name (vite-env.d.ts) is fine and is not reported.
import { existsSync, readdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const SOURCE_EXTENSIONS = ['.ts', '.js', '.mts', '.mjs'];

function* walk(directory) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    if (entry.name === 'node_modules' || entry.name === 'dist') continue;
    const full = path.join(directory, entry.name);
    if (entry.isDirectory()) yield* walk(full);
    else if (entry.isFile()) yield full;
  }
}

function hasSource(declaration) {
  const base = declaration.slice(0, -'.d.ts'.length);
  // `Foo.svelte.d.ts` describes `Foo.svelte`; `foo.d.ts` describes `foo.ts`/`foo.js`.
  if (base.endsWith('.svelte')) return existsSync(base);
  return SOURCE_EXTENSIONS.some((extension) => existsSync(base + extension));
}

export function findEmittedDeclarations(frontendRoot) {
  const packagesRoot = path.join(frontendRoot, 'packages');
  const found = [];
  for (const name of readdirSync(packagesRoot)) {
    const sourceRoot = path.join(packagesRoot, name, 'src');
    if (!existsSync(sourceRoot)) continue;
    for (const file of walk(sourceRoot)) {
      if (file.endsWith('.d.ts.map') || (file.endsWith('.d.ts') && hasSource(file))) {
        found.push(path.relative(frontendRoot, file).split(path.sep).join('/'));
      }
    }
  }
  return found.sort();
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const frontendRoot = path.resolve(
    process.env.EMITTED_DECLARATIONS_ROOT || path.join(path.dirname(fileURLToPath(import.meta.url)), '..')
  );
  const found = findEmittedDeclarations(frontendRoot);
  if (found.length > 0 && process.argv.includes('--delete')) {
    for (const file of found) rmSync(path.join(frontendRoot, file));
    console.log(`check:declarations: deleted ${found.length} emitted declaration file(s).`);
    process.exit(0);
  }
  if (found.length > 0) {
    console.error(
      `check:declarations: ${found.length} compiler-emitted declaration file(s) next to package sources.\n` +
        'svelte-package ships these instead of generating current ones. They are build output, not source:\n' +
        'delete exactly these files with: npm run check:declarations -- --delete\n'
    );
    for (const file of found.slice(0, 20)) console.error(`  ${file}`);
    if (found.length > 20) console.error(`  ... and ${found.length - 20} more`);
    process.exit(1);
  }
  console.log('check:declarations: no emitted declarations next to package sources.');
}
