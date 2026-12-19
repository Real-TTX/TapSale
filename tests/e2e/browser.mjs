// The browser of every script here: Playwright's own headless shell. Never an installed Edge or Chrome on Windows: each of their starts with a fresh profile counts as a
// failed logon there. On Linux (CI) Playwright's Chromium, or the channel of PLAYWRIGHT_CHANNEL.
import fs from 'node:fs';
import path from 'node:path';
import { chromium } from 'playwright-core';

function target() {
  if (process.platform !== 'win32') return process.env.PLAYWRIGHT_CHANNEL ? { channel: process.env.PLAYWRIGHT_CHANNEL } : {};
  const root = path.join(process.env.LOCALAPPDATA || '', 'ms-playwright');
  const shells = fs.existsSync(root) ? fs.readdirSync(root).filter(d => d.startsWith('chromium_headless_shell-')) : [];
  shells.sort((a, b) => Number(b.split('-')[1]) - Number(a.split('-')[1]));
  for (const d of shells) {
    const exe = path.join(root, d, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
    if (fs.existsSync(exe)) return { executablePath: exe };
  }
  throw new Error('No headless shell of Playwright: npx playwright install chromium-headless-shell');
}

export const launch = (options = {}) => chromium.launch({ ...target(), headless: true, ...options });
