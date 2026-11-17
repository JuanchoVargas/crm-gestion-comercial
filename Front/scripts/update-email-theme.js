// Sync SCSS theme colors into email template (low-risk build step)
// Reads Front/src/assets/scss/_vars.scss and updates Front/public/store/tpl/mail.html
// Replaces occurrences of default colors with the current SCSS values.

import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const varsPath = path.resolve(__dirname, '../src/assets/scss/_vars.scss');
const tplPath = path.resolve(__dirname, '../public/store/tpl/mail.html');

function readFile(p) { return fs.readFileSync(p, 'utf8'); }
function writeFile(p, c) { fs.writeFileSync(p, c, 'utf8'); }

function extractVar(src, name) {
	const re = new RegExp(`\\$${name}\\s*:\\s*([^;]+);`);
	const m = src.match(re);
	if (!m) return null;
	return m[1].trim();
}

function normalizeColor(val) {
	// Accept hex or functions; for email template we expect hex (#rrggbb). If function, skip.
	if (!val) return null;
	if (val.startsWith('#')) return val;
	// Common named variables could be resolved here; keep simple for now
	return null;
}

try {
	const scss = readFile(varsPath);
	const mainColorRaw = extractVar(scss, 'main-color');
	const textColorRaw = extractVar(scss, 'text');

	const mainColor = normalizeColor(mainColorRaw) || '#3164ca';
	const textColor = normalizeColor(textColorRaw) || '#333333';

	let html = readFile(tplPath);
	// Replace defaults used in the template with current theme values
	html = html.replace(/#3164ca/gi, mainColor);
	html = html.replace(/#333(?![0-9a-fA-F])/gi, textColor); // replace #333 but not #333xxx
	html = html.replace(/#333333/gi, textColor);

	writeFile(tplPath, html);
	console.log(`[update-email-theme] Updated ${path.relative(process.cwd(), tplPath)} with mainColor=${mainColor}, textColor=${textColor}`);
} catch (err) {
	console.error('[update-email-theme] Failed:', err.message);
	process.exitCode = 1;
}
