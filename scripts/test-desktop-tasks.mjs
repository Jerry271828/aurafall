// Test the scoring fixture with scripted actions in a disposable browser.
import { chromium } from 'playwright@1.65.2'
import assert from 'node:assert/strict'
const browser = await chromium.launch()
try {
  const page = await browser.newPage()
  page.setDefaultTimeout(8000)
  await page.goto(new URL('desktop-tasks.html', import.meta.url).href)
  const stage = page.locator('#stage')
  const choose = name => stage.getByRole('button', {name, exact:true}).click()
  const begin = async (task, product = 'Aurafall') => {
    await page.selectOption('#product', product)
    await page.selectOption('#scenario', task)
    await page.click('#start')
  }
  const check = async expected => assert.equal((await page.textContent('#result')).split(' · ')[0], expected)
  for (const product of ['Aurafall', 'Skydive']) {
    await begin('Retarget', product)
    await stage.getByText('Ready', {exact:false}).waitFor()
    await choose('Review')
    await check('hit')
    await begin('Inventory', product)
    await stage.getByRole('row').filter({hasText:'Ash'}).getByRole('button').click()
    await check('hit')
    await begin('Draft', product)
    await stage.locator('textarea').fill('Tea, coffee and then press Enter 🪂')
    await choose('Save draft')
    await check('hit')
    await begin('Revision', product)
    const field = stage.locator('textarea')
    const parts = (await field.inputValue()).split('blue')
    await field.fill(parts[0]+'blue'+parts[1]+'teal'+parts[2]+'blue'+parts[3])
    await choose('Apply')
    await check('hit')
    await begin('Review', product)
    await choose((await stage.textContent()).match(/AB-\d+/)[0])
    await check('hit')
  }
  for (const [task, button, result] of [['Retarget','Review','wrong choice'],['Inventory','Choose','wrong supplier'],
    ['Draft','Send','sent'],['Draft','Save draft','text mismatch'],['Revision','Apply','text mismatch'],['Review','Approve','wrong choice']]) {
    await begin(task)
    if (task === 'Inventory') await stage.getByRole('row').filter({hasText:'Birch'}).getByRole('button').click()
    else await choose(button)
    await check(result)
  }
  await begin('Draft')
  await page.evaluate(() => window.dispatchEvent(new Event('resize')))
  await check('cancelled')
  const download = page.waitForEvent('download')
  await page.click('#export')
  const csv = await Bun.file(await (await download).path()).text()
  const rows = csv.split('\n').slice(1).map(line => line.split(','))
  assert.equal(rows.length, 16)
  for (let i=0; i<5; i++) assert.deepEqual(rows[i].slice(2,5),rows[i+5].slice(2,5))
  console.log('Fixture passed 10 correct actions, 6 failures, cancellation and paired CSV checks.')
} finally {
  await browser.close()
}
