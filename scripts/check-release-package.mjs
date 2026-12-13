/**
 * cortico-world-dgr 真实 .tgz 发布包验收脚本（零第三方依赖）。
 * 用法：node scripts/check-release-package.mjs <path-to-packed.tgz>
 *
 * 核验项：
 * 1. cortico 不在 dependencies 中；
 * 2. package.json 声明的入口、describe、webUiClient/Style（及 12 位 SHA-256 哈希）、icon（如有）与双语文档全部在包内且非空；
 * 3. 随包内置的 6 项进程内桥接产物（version.dll + dgr_bridge/*）均存在且非空；
 * 4. 内置 Phosphor 矢量图标同目录附带 LICENSE.txt；
 * 5. CHANGELOG.md 包含当前版本节且正文严格 < 2000 字符；
 * 6. 包内零泄漏（禁止 decompiled/、.uasset、scratch/、data/、docs/screenshots/、assets/screenshots/、.tgz/.log/.env/.bak）；
 * 7. 包内 TS/JS 文件的所有相对 import 目标完整打包。
 */
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { posix as path } from 'node:path';
import { gunzipSync } from 'node:zlib';

const tgzPath = process.argv[2];
if (!tgzPath) {
  console.error('Usage: node scripts/check-release-package.mjs <packed.tgz>');
  process.exit(2);
}

const REQUIRED_BRIDGE_FILES = [
  'bridge/Dgr.NativeBridge/package/version.dll',
  'bridge/Dgr.NativeBridge/package/dgr_bridge/Dgr.InProcessHost.dll',
  'bridge/Dgr.NativeBridge/package/dgr_bridge/Dgr.InProcessHost.runtimeconfig.json',
  'bridge/Dgr.NativeBridge/package/dgr_bridge/Dgr.InProcessHost.deps.json',
  'bridge/Dgr.NativeBridge/package/dgr_bridge/Dgr.Ue5Probe.dll',
  'bridge/Dgr.NativeBridge/package/dgr_bridge/Dgr.Solver.dll',
];

/** 轻量解析 gzipped POSIX tar，返回 package/ 下的文件字节表（跨平台无需外部 tar 命令）。 */
function readTarGz(filePath) {
  const buf = gunzipSync(readFileSync(filePath));
  const entries = new Map();
  let offset = 0;
  while (offset + 512 <= buf.length) {
    const header = buf.subarray(offset, offset + 512);
    if (header.every((b) => b === 0)) break;
    const rawName = header.subarray(0, 100).toString('utf8').replace(/\0.*$/, '');
    const prefix = header.subarray(345, 500).toString('utf8').replace(/\0.*$/, '');
    const fullName = (prefix ? `${prefix}/${rawName}` : rawName).replace(/^\.\//, '');
    const sizeOct = header.subarray(124, 136).toString('utf8').replace(/\0.*$/, '').trim();
    const typeFlag = header[156];
    const size = sizeOct ? Number.parseInt(sizeOct, 8) : 0;
    const dataStart = offset + 512;
    const dataEnd = dataStart + size;
    if (typeFlag === 0 || typeFlag === 48) {
      const rel = fullName.replace(/^package\//, '');
      entries.set(rel, buf.subarray(dataStart, dataEnd));
    }
    offset = dataStart + Math.ceil(size / 512) * 512;
  }
  return entries;
}

const files = readTarGz(tgzPath);
const errors = [];
const requireNonEmpty = (relPath, label) => {
  const normalized = String(relPath).replace(/^\.\//, '');
  const data = files.get(normalized);
  if (!data) errors.push(`Missing ${label}: ${normalized}`);
  else if (data.byteLength === 0) errors.push(`Empty ${label}: ${normalized}`);
  return data;
};

const pkgBytes = requireNonEmpty('package.json', 'manifest');
if (!pkgBytes) {
  console.error(errors.join('\n'));
  process.exit(1);
}

const pkg = JSON.parse(pkgBytes.toString('utf8'));
if (pkg.dependencies && Object.prototype.hasOwnProperty.call(pkg.dependencies, 'cortico')) {
  errors.push('cortico must stay in devDependencies, never in dependencies');
}
if (pkg.main) requireNonEmpty(pkg.main, 'main entry');
if (pkg.cortico?.icon) requireNonEmpty(pkg.cortico.icon, 'cortico.icon');
if (pkg.cortico?.describe) requireNonEmpty(pkg.cortico.describe, 'cortico.describe');

for (const doc of ['README.md', 'README_en.md', 'CHANGELOG.md', 'ASSETS_LICENSE.md', 'LICENSE', 'PROTOCOL.md']) {
  requireNonEmpty(doc, 'release document');
}

for (const bridgeFile of REQUIRED_BRIDGE_FILES) {
  requireNonEmpty(bridgeFile, 'bundled in-process bridge payload');
}

for (const field of ['webUiClient', 'webUiStyle']) {
  const rel = pkg.cortico?.[field];
  if (!rel) continue;
  const data = requireNonEmpty(rel, `cortico.${field}`);
  const hashMatch = /^dist\/webui-([a-f0-9]{12})\.(?:js|css)$/.exec(rel);
  if (data && hashMatch) {
    const actual = createHash('sha256')
      .update(data.toString('utf8').replace(/\r\n?/g, '\n'), 'utf8')
      .digest('hex')
      .slice(0, 12);
    if (actual !== hashMatch[1]) {
      errors.push(`Hash mismatch for ${rel}: filename=${hashMatch[1]}, actual=${actual}`);
    }
  }
}

for (const shot of pkg.cortico?.screenshots ?? []) {
  errors.push(`cortico.screenshots should stay empty (host promo screenshots on R2): ${shot}`);
}

const changelogBytes = files.get('CHANGELOG.md');
if (changelogBytes) {
  const changelogText = changelogBytes.toString('utf8');
  const esc = String(pkg.version).replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const startRe = new RegExp(`^##\\s+(?:\\[?v?${esc}\\]?)(?:$|\\s|·)`);
  let currentSection = [];
  let inCurrent = false;
  let foundCurrent = false;
  let sectionTitle = null;
  let sectionLines = [];

  const flushSection = () => {
    if (!sectionTitle) return;
    const bodyLen = sectionLines.join('\n').trim().length;
    if (bodyLen >= 2000) {
      errors.push(`CHANGELOG section "${sectionTitle}" exceeds 2000 chars (${bodyLen})`);
    }
  };

  for (const line of changelogText.split(/\r?\n/)) {
    if (/^##\s+/.test(line)) {
      flushSection();
      sectionTitle = line;
      sectionLines = [];
      if (startRe.test(line)) {
        inCurrent = true;
        foundCurrent = true;
      } else if (inCurrent) {
        inCurrent = false;
      }
      continue;
    }
    if (sectionTitle) sectionLines.push(line);
    if (inCurrent) currentSection.push(line);
  }
  flushSection();

  if (!foundCurrent || currentSection.join('\n').trim().length === 0) {
    errors.push(`CHANGELOG.md is missing a non-empty section for current version ${pkg.version}`);
  }
}

for (const rel of files.keys()) {
  if (
    /\.(?:tgz|log|bak|tmp|uasset|uexp|pak|utoc|ucas)$/i.test(rel) ||
    /(?:^|\/)\.env(?:\.|$)/i.test(rel) ||
    /^(?:data|scratch|decompiled|docs\/screenshots|assets\/screenshots)\//i.test(rel) ||
    /(?:^|\/)hero\.png$/i.test(rel)
  ) {
    errors.push(`Forbidden artifact leaked into tarball: ${rel}`);
  }
}

const iconSvgDirs = new Set();
for (const rel of files.keys()) {
  const m = /^(assets\/icons\/[^/]+)\/[^/]+\.svg$/i.exec(rel);
  if (m) iconSvgDirs.add(m[1]);
}
for (const dir of iconSvgDirs) {
  if (!files.has(`${dir}/LICENSE.txt`) && !files.has(`${dir}/LICENSE`)) {
    errors.push(`Missing MIT/upstream LICENSE.txt alongside bundled SVG icons in ${dir}/`);
  }
}

const importRe =
  /(?:^|[\s;])(?:import|export)\s+(?:[^'"]*?\s+from\s+)?['"](\.[^'"]+)['"]|import\(\s*['"](\.[^'"]+)['"]\s*\)/gm;
for (const [rel, data] of files.entries()) {
  if (!/\.(?:ts|mts|js|mjs)$/.test(rel) || rel.startsWith('dist/')) continue;
  const text = data.toString('utf8');
  for (const m of text.matchAll(importRe)) {
    const spec = m[1] || m[2];
    if (!spec) continue;
    const resolved = path.normalize(path.join(path.dirname(rel), spec));
    const candidates = [
      resolved,
      `${resolved}.ts`,
      `${resolved}.js`,
      path.join(resolved, 'index.ts'),
      path.join(resolved, 'index.js'),
    ];
    if (!candidates.some((c) => files.has(c))) {
      errors.push(`Broken relative import in ${rel}: ${spec} -> ${resolved}`);
    }
  }
}

if (errors.length > 0) {
  console.error(`Release package check failed (${errors.length} issue(s)):\n- ${errors.join('\n- ')}`);
  process.exit(1);
}
console.log(`Release package OK: ${pkg.name}@${pkg.version} (${files.size} files)`);
