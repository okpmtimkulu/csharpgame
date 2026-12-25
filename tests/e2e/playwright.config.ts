import { defineConfig } from '@playwright/test';

// Build the game first: dotnet build src/GoLive.Api
export default defineConfig({
  // Every file plays in a studio of its own (see studio.ts), so the files can run at the same time.
  workers: 3,
  timeout: 90_000,
  expect: { timeout: 15_000 },
  reporter: [['list'], ['junit', { outputFile: 'results.xml' }]],
  use: {
    viewport: { width: 1440, height: 900 },
    screenshot: 'only-on-failure',
    trace: 'retain-on-failure',
    // For computers that already have a browser.
    launchOptions: { executablePath: process.env['CHROMIUM_PATH'] || undefined },
  },
});
