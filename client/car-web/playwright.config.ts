import { defineConfig, devices } from '@playwright/test';

/**
 * UI automation of the demo path. Prerequisites: API running on https://localhost:7180 with the synthetic
 * users provisioned, and CAR_E2E_PASSWORD set to their (locally chosen, never committed) password.
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 120_000,
  fullyParallel: false,
  workers: 1,
  reporter: [['list']],
  use: {
    baseURL: 'https://localhost:4200',
    ignoreHTTPSErrors: true, // local dev certificate
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'], channel: 'chromium' } },
  ],
  webServer: {
    command: 'npm start',
    url: 'https://localhost:4200',
    ignoreHTTPSErrors: true,
    reuseExistingServer: true,
    timeout: 180_000,
  },
});
