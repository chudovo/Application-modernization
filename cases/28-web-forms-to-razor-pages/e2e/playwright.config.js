// The same tests run against whichever application answers at APP_URL.
const { defineConfig } = require('@playwright/test');

module.exports = defineConfig({
  testDir: './tests',
  workers: 1, // one application, one set of data, put back before each test
  retries: 0,
  timeout: 30000,
  reporter: process.env.PW_JSON ? [['json', { outputFile: process.env.PW_JSON }]] : [['list']],
  use: {
    baseURL: process.env.APP_URL || 'http://localhost:5080',
    locale: 'de-DE',
    acceptDownloads: true,
  },
});
