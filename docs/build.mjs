// Run "node docs/build.mjs". Both pages work without client-side translation or a backend.
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

const here = fileURLToPath(new URL('.', import.meta.url));
const out = join(here, '..', 'build', 'pages');
const read = file => readFileSync(join(here, file), 'utf8');
const template = read('template.html');
const strings = JSON.parse(read('strings.json'));
const info = read('../src/AppInfo.cs');
const version = info.match(/const string Version = "([\d.]+)"/)[1];
const email = info.match(/const string Email = "([^"]+)"/)[1];
const github = 'https://github.com/KN-develop/kadr-raw';
const site = 'https://kn-develop.github.io/kadr-raw/';
const html = value => value.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('"','&quot;');
const assets = join(out, 'assets');
mkdirSync(assets, { recursive: true });
for (const name of ['site.css','site.js','mark.svg','railway.webp']) {
  copyFileSync(join(here, 'assets', name), join(assets, name));
}
for (const lang of ['ru', 'en']) {
  const en = lang === 'en';
  const dir = en ? 'en/' : '';
  const vars = {
    lang, version, email, site, github, canonical: site + dir, base: en ? '../' : './',
    manual: github + '/blob/main/' + (en ? 'README.en.md' : 'README.md'),
    download: github + '/releases/latest/download/'
  };
  for (const [key, translations] of Object.entries(strings)) {
    const text = translations[lang];
    if (!text?.trim() || (en && /[А-Яа-яЁё]/.test(text))) throw Error('Check translation: ' + key + ' / ' + lang);
    vars[key] = text;
  }
  const output = template.replace(/{{(\w+)}}/g, (_, key) => {
    if (!Object.hasOwn(vars, key)) throw Error('Missing template value: ' + key);
    return html(vars[key]);
  });
  for (const mode of ['cull','develop']) {
    const name = mode + '-' + lang + '.png';
    copyFileSync(join(here, 'assets', name), join(assets, name));
  }
  mkdirSync(join(out, dir), { recursive: true });
  writeFileSync(join(out, dir, 'index.html'), output);
  console.log('Built ' + vars.canonical + ' for ' + version);
}
