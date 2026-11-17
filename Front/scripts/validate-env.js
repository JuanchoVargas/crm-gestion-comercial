// Simple env validator for Vite envs used by this project
// Run as: node ./scripts/validate-env.js

import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
// Load .env files so this script can be run directly (node) and still pick up Front/.env.*
// We prefer dotenv but keep this optional to avoid adding a dependency if not present.
try {
	const dotenv = await import('dotenv');
	const root = path.resolve(__dirname, '..');
	// Load files if they exist. Order: .env, .env.development, .env.production (later files override)
	['.env', '.env.development', '.env.production'].forEach((f) => {
		const p = path.join(root, f);
		if (fs.existsSync(p)) {
			dotenv.config({ path: p });
		}
	});
} catch (e) {
	// dotenv not installed — parse .env files manually
	const root = path.resolve(__dirname, '..');
	function parseEnvFile(filePath) {
		try {
			const content = fs.readFileSync(filePath, { encoding: 'utf8' });
			const lines = content.split(/\r?\n/);
			lines.forEach((line) => {
				line = line.trim();
				if (!line || line.startsWith('#')) return;
				const eq = line.indexOf('=');
				if (eq === -1) return;
				const key = line.substring(0, eq).trim();
				let val = line.substring(eq + 1).trim();
				// Remove surrounding quotes
				if ((val.startsWith('"') && val.endsWith('"')) || (val.startsWith("'") && val.endsWith("'"))) {
					val = val.substring(1, val.length - 1);
				}
				if (!process.env[key]) process.env[key] = val;
			});
		} catch (err) {
			// ignore missing files
		}
	}
	['.env', '.env.development', '.env.production'].forEach((f) => {
		const p = path.join(root, f);
		if (fs.existsSync(p)) parseEnvFile(p);
	});
}

const required = [
	'VITE_API_BASE_URL'
];

// Vite would normally load .env files at build time; this script attempts to load them as well.
const missing = required.filter(k => !process.env[k] && !process.env[k.toLowerCase()]);

if (missing.length > 0) {
	console.error('[validate-env] ERROR: Missing environment variables:', missing.join(', '));
	console.error('[validate-env] Set them in Front/.env.development (for local dev) or Front/.env.production (for prod), or export them in your CI before building.');
	console.error('[validate-env] Example (bash): export VITE_API_BASE_URL=https://api.example.com');
	// Fail the build so CI does not produce a broken production bundle.
	process.exit(1);
} else {
	console.log('[validate-env] OK');
}
