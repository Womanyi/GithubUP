// temporary diagnostic script (removed after investigation)
const fs = require('node:fs');
const path = require('node:path');
const pkgDir = path.dirname(require.resolve('@deepseek-ai/dsh-tool-web/package.json', { paths: [process.env.DSH_INSTALL_DIR] }));
function walk(dir, depth) {
  if (depth > 4) return;
  for (const e of fs.readdirSync(dir, { withFileTypes: true }).slice(0, 200)) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { console.log(p + '/'); walk(p, depth + 1); }
    else console.log(path.relative(pkgDir, p) + '  ' + fs.statSync(p).size + 'B');
  }
}
walk(pkgDir, 0);
