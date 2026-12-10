// Builds public/index.html from src/index.html, filling in the current program versions,
// and copies the downloadable programs into public/download/.
// SupraWeed and HashPot: obj/Version.cs written by SupraWeed's build.bat (one version for both exes).
// Toolbox: $script:toolboxVersion in console\console-ui.ps1. SUSpector, youSBee and FlashStashBee: their own
// app\*.version files. HashPot is copied from the disk. youSBee and FlashStashBee are downloaded from the GitHub
// Releases that Actions made for the tags yousbee-v<version> and flashstashbee-v<version>
// (.github/workflows/release-yousbee.yml and release-flashstashbee.yml), so the site gives out only what was built
// from the repository and can be signed (CODE_SIGNING.md), never a build of this computer.
const fs = require('fs');
const path = require('path');

const root = __dirname;
// The site is get-comp-info/site; SupraWeed (HashPot) is a separate project next to get-comp-info.
const repo = path.join(root, '..');
const projects = path.join(repo, '..');
const download = path.join(root, 'public', 'download');
const RELEASES = 'https://github.com/bobanko/get-comp-info/releases/download/';
const YOUSBEE_RELEASE = RELEASES + 'yousbee-v';
const FLASHSTASHBEE_RELEASE = RELEASES + 'flashstashbee-v';

// file: in this repository ("app/...") or, with base = projects, in a project next to it ("SupraWeed/...").
function readVersion(file, pattern, base = repo) {
  try {
    const m = fs.readFileSync(path.join(base, file), 'utf8').match(pattern);
    if (m) return m[1];
  } catch (e) { /* project missing: fall through */ }
  console.warn('Version not found in ' + file);
  return '—';
}

function size(bytes) {
  return Math.round(bytes / 1024) + ' КБ';
}

// Copies a program into public/download/ and returns its size for the button ("212 КБ").
// A missing file stops the build: the page must not link to a file that is not there.
function publish(file, name) {
  const from = path.join(projects, file);
  if (!fs.existsSync(from)) {
    console.error('Not found: ' + from + ' (build the program first)');
    process.exit(1);
  }
  fs.mkdirSync(download, { recursive: true });
  fs.copyFileSync(from, path.join(download, name));
  return size(fs.statSync(from).size);
}

// Downloads a program of a GitHub Release into public/download/; a missing release stops the build too.
async function publishRelease(url, name) {
  const response = await fetch(url, { redirect: 'follow' });
  const bytes = response.ok ? Buffer.from(await response.arrayBuffer()) : null;
  // a Windows program starts with "MZ"
  if (!bytes || bytes.length < 2 || bytes[0] !== 0x4d || bytes[1] !== 0x5a) {
    console.error('Not downloaded: ' + url + ' (HTTP ' + response.status + '). Push the tag of this version first, ' +
      'GitHub Actions publishes the release in a few minutes.');
    process.exit(1);
  }
  fs.mkdirSync(download, { recursive: true });
  fs.writeFileSync(path.join(download, name), bytes);
  return size(bytes.length);
}

async function main() {
  const supraWeedVersion = readVersion('SupraWeed/obj/Version.cs', /Text\s*=\s*"([^"]+)"/, projects);
  const youSBeeVersion = readVersion('app/youSBee.version', /^\s*(\S+)/);
  const flashStashBeeVersion = readVersion('app/FlashStashBee.version', /^\s*(\S+)/);
  const values = {
    SUPRAWEED_VERSION: supraWeedVersion,
    HASHPOT_VERSION: supraWeedVersion,
    HASHPOT_SIZE: publish('SupraWeed/bin/HashPot.exe', 'HashPot.exe'),
    TOOLBOX_VERSION: readVersion('console/console-ui.ps1', /\$script:toolboxVersion\s*=\s*'([^']+)'/),
    SUSPECTOR_VERSION: readVersion('app/SUSpector.version', /^\s*(\S+)/),
    FLASHSTASHBEE_VERSION: flashStashBeeVersion,
    FLASHSTASHBEE_SIZE: await publishRelease(FLASHSTASHBEE_RELEASE + flashStashBeeVersion + '/FlashStashBee.exe', 'FlashStashBee.exe'),
    YOUSBEE_VERSION: youSBeeVersion,
    YOUSBEE_SIZE: await publishRelease(YOUSBEE_RELEASE + youSBeeVersion + '/youSBee.exe', 'youSBee.exe'),
    YEAR: String(new Date().getFullYear()),
  };

  // Pages with {{NAME}} marks: the main page and the landings (the SUSpector one has only the year: it reads its
  // version from /api/suspector/latest in the browser).
  const pages = ['index.html', 'hashpot/index.html', 'toolbox/index.html', 'suspector/index.html', 'yousbee/index.html',
    'flashstashbee/index.html', 'supraweed/index.html'];
  for (const page of pages) {
    const html = fs.readFileSync(path.join(root, 'src', page), 'utf8')
      .replace(/\{\{(\w+)\}\}/g, (all, key) => (key in values ? values[key] : all));
    fs.mkdirSync(path.dirname(path.join(root, 'public', page)), { recursive: true });
    fs.writeFileSync(path.join(root, 'public', page), html);
  }

  console.log('SupraWeed ' + values.SUPRAWEED_VERSION + ', HashPot ' + values.HASHPOT_VERSION +
    ' (' + values.HASHPOT_SIZE + '), Toolbox ' + values.TOOLBOX_VERSION + ', SUSpector ' + values.SUSPECTOR_VERSION +
    ', youSBee ' + values.YOUSBEE_VERSION + ' (' + values.YOUSBEE_SIZE + ')' +
    ', FlashStashBee ' + values.FLASHSTASHBEE_VERSION + ' (' + values.FLASHSTASHBEE_SIZE + ')');
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
