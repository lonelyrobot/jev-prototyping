import { expect, test, type Page } from '@playwright/test'

// Playwright can't drag from the operating system, so this generates an image on a canvas in the
// page and dispatches the drag events on the zone with it.
async function dropGeneratedImage(page: Page, width: number, height: number) {
  const dataTransfer = await page.evaluateHandle(
    async (size) => {
      const canvas = document.createElement('canvas')
      canvas.width = size.width
      canvas.height = size.height
      const context = canvas.getContext('2d')!
      context.fillStyle = '#1cac78'
      context.fillRect(0, 0, size.width, size.height)
      const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/png'))

      const transfer = new DataTransfer()
      transfer.items.add(new File([blob!], 'generated.png', { type: 'image/png' }))
      return transfer
    },
    { width, height },
  )

  const zone = page.locator('.drop-zone')
  await zone.dispatchEvent('dragenter', { dataTransfer })
  await zone.dispatchEvent('dragover', { dataTransfer })
  await zone.dispatchEvent('drop', { dataTransfer })
}

// The API's stub auth signs every local request in as this allowed user.
async function openSignedIn(page: Page) {
  await page.goto('/')
  await expect(page.getByText('stub-user@example.com')).toBeVisible()
  await expect(page.locator('.drop-zone')).toBeVisible()
}

test('a valid image shows the stub result from the API', async ({ page }) => {
  await openSignedIn(page)
  await dropGeneratedImage(page, 400, 400)

  const results = page.getByRole('region', { name: 'Results' })
  await expect(results.getByRole('heading', { name: 'Pots and pans' })).toBeVisible()
  await expect(results.locator('.section-name')).toHaveText('Kitchen and housewares')
  await expect(results.getByText('60% item, 75% section confidence')).toBeVisible()
  // StubClassifier returns both lists unsorted, so this also checks the API's sorting.
  const items = page.getByRole('list', { name: 'Item types in Kitchen and housewares' }).getByRole('listitem')
  await expect(items).toHaveCount(3)
  await expect(items.first()).toContainText('Pots and pans')
  const sections = page.getByRole('list', { name: 'Sections' }).getByRole('listitem')
  await expect(sections).toHaveCount(4)
  await expect(sections.first()).toContainText('Kitchen and housewares')
  await expect(page.getByRole('img', { name: 'Your upload' })).toBeVisible()
})

test('an image the API rejects shows its aspect-ratio message', async ({ page }) => {
  await openSignedIn(page)
  await dropGeneratedImage(page, 2000, 100)

  await expect(page.getByRole('alert')).toContainText('Aspect ratio too extreme')
  await expect(page.getByRole('region', { name: 'Results' })).toHaveCount(0)
})

test('signed out, the page offers Google sign-in instead of the drop zone', async ({ page }) => {
  // Stub auth always signs in, so the signed-out answer is faked in the browser.
  await page.route('**/auth/me', (route) => route.fulfill({ status: 401 }))
  await page.goto('/')

  const signIn = page.getByRole('link', { name: 'Sign in with Google' })
  await expect(signIn).toHaveAttribute('href', '/auth/login')
  await expect(page.locator('.drop-zone')).toHaveCount(0)
})
test('on a phone-sized screen, the page scrolls down to the results', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 700 })
  await openSignedIn(page)
  expect(await page.evaluate(() => window.scrollY)).toBe(0)

  await dropGeneratedImage(page, 400, 400)

  // The scroll is animated. It ends with the results' top near the window's top, or at the bottom
  // of the page if that comes first, so either way all of the results end up on screen.
  const results = page.getByRole('region', { name: 'Results' })
  await expect(results).toBeInViewport({ ratio: 1 })
  expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(0)
})
