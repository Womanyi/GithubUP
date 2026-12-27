// temporary diagnostic script (removed after investigation)
const fs = require('node:fs');
const path = require('node:path');
const base = process.env.DSH_INSTALL_DIR;
console.log('electron', process.versions.electron, 'node', process.versions.node, 'openssl', process.versions.openssl);
const pkg = JSON.parse(fs.readFileSync(path.join(base, 'package.json'), 'utf8'));
console.log('pkg', pkg.name, pkg.version);
console.log('--- install dir');
for (const n of fs.readdirSync(base).slice(0, 100)) console.log(n);
console.log('--- node_modules/@deepseek-ai');
let scope = path.join(base, 'node_modules', '@deepseek-ai');
try {
  for (const n of fs.readdirSync(scope).slice(0, 300)) if (/fetch|web|http|net|tool|browser|search/i.test(n)) console.log(n);
} catch (e) { console.log('ERR', e.message); }
console.log('--- resolved path candidates');
for (const name of ['@deepseek-ai/dsh-tool-fetch', '@deepseek-ai/dsh-tool-web', '@deepseek-ai/dsh-tool-web-fetch', '@deepseek-ai/dsh-tool-fetch-url', '@deepseek-ai/dsh-tool-fetch-web']) {
  try {
    const p = require.resolve(name + '/package.json', { paths: [process.env.DSH_INSTALL_DIR] });
    console.log(name, '=>', p);
  } catch (e) { /* not present */ }
}
