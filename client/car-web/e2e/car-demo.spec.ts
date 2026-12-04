import { expect, Page, test } from '@playwright/test';

const password = process.env['CAR_E2E_PASSWORD'] ?? '';
test.skip(!password, 'Set CAR_E2E_PASSWORD to the synthetic users password (see README).');

// Synthetic file contents (never real plant documents).
const png = Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), Buffer.alloc(2048, 7)]);
const exe = Buffer.concat([Buffer.from('MZ'), Buffer.alloc(512, 0)]);
const pdf = Buffer.from('%PDF-1.7\n% synthetic work instruction rev B\n%%EOF');

async function signIn(page: Page, email: string): Promise<void> {
  await page.goto('/login');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
}

async function signOut(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Sign in to CAR' })).toBeVisible();
}

async function act(page: Page, action: string, comment?: string): Promise<void> {
  await page.getByRole('group', { name: 'Available actions' }).getByRole('button', { name: action }).click();
  const dialog = page.getByRole('dialog');
  if (comment) await dialog.getByLabel('Comment (required)').fill(comment);
  await dialog.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByRole('status').filter({ hasText: `${action}: done.` })).toBeVisible();
}

async function saveStep(page: Page, label: string, value: string): Promise<void> {
  await page.getByLabel(`${label} (required to move on)`).fill(value);
  await page.getByRole('button', { name: `Save ${label.toLowerCase()}` }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Saved.' })).toBeVisible();
}

const status = (page: Page) => page.locator('header car-status-badge');

test('demo script: raise, attach, open, work, reject, close, history', async ({ page }) => {
  const title = `Weld porosity on frame batch AR-1042 (${Date.now()})`;
  const due = new Date(Date.now() + 14 * 86_400_000).toISOString().slice(0, 10);

  // 1. Initiator raises the CAR, attaches a photo, tries bad files, then opens it.
  await signIn(page, 'initiator-a@acme.test');
  await page.getByRole('link', { name: 'Raise a CAR' }).first().click();
  await page.getByLabel('Title *').fill(title);
  await page.getByLabel('Description *').fill('Synthetic: porosity found on sample welds.');
  await page.getByLabel('Source *').selectOption('ProductionNonconformance');
  await page.getByLabel('Severity *').selectOption('High');
  await page.getByLabel('Plant *').fill('Acme Rockets - Plant 1');
  await page.getByLabel('Part number').fill('AR-1042');
  await page.getByLabel('Due date (plant-local)').fill(due);
  await page.getByLabel('Owner', { exact: true }).selectOption({ label: 'Owner A (synthetic) (owner-a@acme.test)' });
  await page.getByLabel('Approver', { exact: true }).selectOption({ label: 'Approver A (synthetic) (approver-a@acme.test)' });
  await page.getByRole('button', { name: 'Save as Draft' }).click();
  await expect(page.getByRole('heading', { level: 1 })).toContainText(title);
  await expect(status(page)).toHaveText('Draft');
  const carUrl = page.url();

  const fileInput = page.getByLabel(/Add evidence/);
  await fileInput.setInputFiles({ name: 'weld-photo.png', mimeType: 'image/png', buffer: png });
  await expect(page.getByRole('link', { name: 'weld-photo.png' })).toBeVisible();

  await fileInput.setInputFiles({ name: 'tool.exe', mimeType: 'application/octet-stream', buffer: exe });
  await expect(page.getByRole('alert')).toContainText('tool.exe');
  await fileInput.setInputFiles({ name: 'renamed.pdf', mimeType: 'application/pdf', buffer: exe });
  await expect(page.getByRole('alert')).toContainText('does not match');

  await act(page, 'Open CAR');
  await expect(status(page)).toHaveText('Open');
  await signOut(page);

  // 2. Owner works the CAR.
  await signIn(page, 'owner-a@acme.test');
  await page.goto(carUrl);
  await act(page, 'Start containment');
  await saveStep(page, 'Containment action', 'Quarantine 120 frames');
  await act(page, 'Move to root cause analysis');
  await saveStep(page, 'Root cause', 'Shielding gas flow too low');
  await act(page, 'Move to corrective action');
  await saveStep(page, 'Corrective action plan', 'Add gas-flow check to the setup sheet');
  await page.getByLabel(/Add evidence/).setInputFiles({ name: 'work-instruction.pdf', mimeType: 'application/pdf', buffer: pdf });
  await expect(page.getByRole('link', { name: 'work-instruction.pdf' })).toBeVisible();
  await act(page, 'Send to verification');
  await expect(status(page)).toHaveText('Verification');
  await expect(page.getByText('No workflow actions are available to you at this step.')).toBeVisible();
  await signOut(page);

  // 3. Approver rejects once, owner fixes, approver closes.
  await signIn(page, 'approver-a@acme.test');
  await page.goto(carUrl);
  await act(page, 'Reject (send back)', 'Work instruction revision missing');
  await expect(status(page)).toHaveText('Corrective action');
  await signOut(page);

  await signIn(page, 'owner-a@acme.test');
  await page.goto(carUrl);
  await saveStep(page, 'Corrective action plan', 'Add gas-flow check; work instruction rev B attached');
  await act(page, 'Send to verification');
  await signOut(page);

  await signIn(page, 'approver-a@acme.test');
  await page.goto(carUrl);
  await saveStep(page, 'Verification notes', 'Three follow-up lots passed');
  await act(page, 'Close CAR');
  await expect(status(page)).toHaveText('Closed');
  await expect(page.getByLabel(/Add evidence/)).toHaveCount(0); // read-only once closed

  // 4. History timeline shows attachments and transitions, newest first.
  const timeline = page.getByRole('region', { name: 'History' });
  await expect(timeline).toContainText('Status: Verification → Closed');
  await expect(timeline).toContainText('Attachment added: weld-photo.png');
  await expect(timeline).toContainText('Work instruction revision missing');
});

test('signed-in user without a CAR role sees the no-access page', async ({ page }) => {
  await page.goto('/login');
  await page.getByLabel('Email').fill('norole@acme.test');
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'No access' })).toBeVisible();
});
