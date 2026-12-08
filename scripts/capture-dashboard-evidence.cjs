'use strict';

const fs = require('node:fs/promises');
const path = require('node:path');

const gridSelector = '[class*="react-grid-layout-container"]';

async function gridState(page) {
    return page.evaluate((selector) => {
        const grid = document.querySelector(selector);
        if (!grid) throw new Error('Dashboard widget grid not found.');
        const bounds = grid.getBoundingClientRect();
        return {
            titles: Array.from(grid.querySelectorAll('h4'), element => element.innerText),
            height: grid.clientHeight,
            scrollHeight: grid.scrollHeight,
            top: bounds.top,
            bottom: bounds.bottom,
            viewportHeight: innerHeight,
            overflows: Array.from(grid.querySelectorAll('[role="region"] *'))
                .filter(element => element.clientWidth > 0 && element.getBoundingClientRect().width > 0 &&
                    element.scrollWidth > element.clientWidth + 2 &&
                    ['auto', 'scroll'].includes(getComputedStyle(element).overflowX))
                .map(element => ({ width: element.clientWidth, total: element.scrollWidth }))
        };
    }, gridSelector);
}

function assertVisibleGrid(state, expectedTitles) {
    if (state.scrollHeight > state.height + 1 || state.top < 0 ||
        state.bottom > state.viewportHeight + 1) {
        throw new Error('Dashboard widgets do not fit vertically. Reduce browser zoom or enlarge the window.');
    }
    if (state.titles.length !== expectedTitles.length ||
        expectedTitles.some(title => !state.titles.includes(title))) {
        throw new Error('Rendered widget titles do not match the dashboard definition.');
    }
}

async function scrollTables(page, index, captures) {
    await page.evaluate(({ selector, index, captures }) => {
        const grid = document.querySelector(selector);
        for (const element of grid.querySelectorAll('[role="region"] *')) {
            if (element.clientWidth > 0 && element.getBoundingClientRect().width > 0 &&
                element.scrollWidth > element.clientWidth + 2 &&
                ['auto', 'scroll'].includes(getComputedStyle(element).overflowX)) {
                element.scrollLeft = captures === 1 ? 0 :
                    (element.scrollWidth - element.clientWidth) * index / (captures - 1);
            }
        }
    }, { selector: gridSelector, index, captures });
}

async function collectDashboardEvidence(page, manifest, definition, outputDirectory) {
    const window = manifest.dashboardWindow;
    if (Date.parse(window.startUtc) !== window.beginEpochMs ||
        Date.parse(window.endUtc) !== window.endEpochMs ||
        window.beginEpochMs >= window.endEpochMs) {
        throw new Error('The absolute dashboard time range is inconsistent.');
    }

    const capturedPages = [];
    for (const entry of manifest.pages) {
        const permalink = new URL(entry.permalink);
        if (permalink.protocol !== 'https:' || permalink.hostname !== 'onenr.io' ||
            permalink.username || permalink.password || permalink.search || permalink.hash) {
            throw new Error(`Invalid New Relic permalink for ${entry.dashboardPage}.`);
        }
        if (!/^[a-zA-Z0-9._-]+$/.test(entry.screenshotPrefix)) {
            throw new Error(`Invalid screenshot prefix for ${entry.dashboardPage}.`);
        }
        const definitionPage = definition.pages.find(item => item.name === entry.dashboardPage);
        if (!definitionPage) throw new Error(`Dashboard definition lacks ${entry.dashboardPage}.`);
        const expectedTitles = definitionPage.widgets.map(widget => widget.title);

        await page.goto(entry.permalink, { waitUntil: 'domcontentloaded' });
        await page.getByRole('tab', { name: entry.dashboardPage, selected: true })
            .waitFor({ timeout: 30000 });
        const resolved = new URL(page.url());
        if (resolved.protocol !== 'https:' || resolved.hostname !== 'one.newrelic.com' ||
            resolved.searchParams.get('begin') !== String(window.beginEpochMs) ||
            resolved.searchParams.get('end') !== String(window.endEpochMs)) {
            throw new Error(`Permalink resolved to an unexpected dashboard or time range: ${entry.dashboardPage}.`);
        }
        await page.waitForTimeout(3000);
        await page.waitForFunction(({ selector, count }) => {
            const grid = document.querySelector(selector);
            return document.visibilityState === 'visible' && grid &&
                grid.querySelectorAll('h4').length === count &&
                !Array.from(grid.querySelectorAll('[role="progressbar"]'))
                    .some(element => element.getBoundingClientRect().width > 0);
        }, { selector: gridSelector, count: expectedTitles.length }, { timeout: 60000 });

        let state = await gridState(page);
        assertVisibleGrid(state, expectedTitles);
        await scrollTables(page, 0, 1);
        const screenshots = [`${entry.screenshotPrefix}.png`];
        await page.screenshot({ path: path.join(outputDirectory, screenshots[0]) });

        state = await gridState(page);
        assertVisibleGrid(state, expectedTitles);
        const captures = Math.max(1, ...state.overflows.map(item => Math.ceil(item.total / item.width)));
        for (let index = 1; index < captures; index++) {
            await scrollTables(page, index, captures);
            const filename = `${entry.screenshotPrefix}-horizontal-${String(index + 1).padStart(2, '0')}.png`;
            await page.screenshot({ path: path.join(outputDirectory, filename) });
            screenshots.push(filename);
        }
        capturedPages.push({ ...entry, screenshots });
        console.log(`${entry.dashboardPage}: ${expectedTitles.length} widgets, ${screenshots.length} screenshots`);
    }
    return { ...manifest, pages: capturedPages };
}

async function main() {
    const manifestPath = process.argv[2];
    if (!manifestPath || !process.env.SIGNALTRIAGE_CDP_URL) {
        throw new Error('Supply a manifest path and a loopback SIGNALTRIAGE_CDP_URL.');
    }
    const endpoint = new URL(process.env.SIGNALTRIAGE_CDP_URL);
    if (endpoint.protocol !== 'http:' || !['localhost', '127.0.0.1', '[::1]'].includes(endpoint.hostname) ||
        endpoint.username || endpoint.password) {
        throw new Error('The browser debugging endpoint must be unauthenticated loopback HTTP.');
    }
    const manifest = JSON.parse(await fs.readFile(manifestPath, 'utf8'));
    const definition = JSON.parse(await fs.readFile(
        path.join(__dirname, '..', 'fixtures', 'signaltriage-dashboard.json'), 'utf8'));
    const { chromium } = require('playwright-core');
    const browser = await chromium.connectOverCDP(endpoint.toString());
    try {
        const candidates = browser.contexts().flatMap(context => context.pages())
            .filter(page => page.url().startsWith('https://one.newrelic.com/'));
        const visible = [];
        for (const candidate of candidates) {
            if (await candidate.evaluate(() => document.visibilityState === 'visible')) visible.push(candidate);
        }
        if (visible.length !== 1) {
            throw new Error('Focus exactly one authenticated New Relic tab in the connected browser.');
        }
        const result = await collectDashboardEvidence(visible[0], manifest, definition, path.dirname(manifestPath));
        await fs.writeFile(manifestPath, `${JSON.stringify(result, null, 2)}\n`, 'utf8');
    } finally {
        await browser.close();
    }
}

module.exports = { collectDashboardEvidence };

if (require.main === module) {
    main().catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}
