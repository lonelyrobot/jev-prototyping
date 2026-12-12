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
  await expect(results.getByRole('heading', { name: 'Electronics' })).toBeVisible()
  await expect(results.getByText('75% confidence')).toBeVisible()
  await expect(results.getByRole('listitem')).toHaveCount(7)
  // StubClassifier returns these unsorted, so this also checks the API's sorting.
  await expect(results.getByRole('listitem').first()).toContainText('Electronics')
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