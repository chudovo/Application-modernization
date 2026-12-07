// @ts-check
const { defineConfig } = require('@playwright/test');

// One test file, four builds. Without APP the run covers the old application and the finished one.
// APP=first-port,first-port-with-request-layer runs the two builds that are expected to fail (see first-port.js).
const apps = {
  before: { port: 4311, root: '../before/app --vendor ../before/node_modules' },
  'first-port': { port: 4312, root: '../first-port/dist' },
  'first-port-with-request-layer': { port: 4313, root: '../first-port/dist-with-request-layer' },
  after: { port: 4314, root: '../after/dist' },
};
const wanted = (process.env.APP ?? 'before,after').split(',');
const selected = Object.entries(apps).filter(([name]) => wanted.includes(name));

module.exports = defineConfig({
  testDir: './tests',
  fullyParallel: false,
  workers: 1,   // the tests share one in-memory backend per application
  reporter: [['list']],
  // A German-speaking office: people type 2,5 and not 2.5.
  use: { locale: 'de-DE', timezoneId: 'Europe/Berlin', trace: 'off' },
  projects: selected.map(([name, app]) => ({ name, use: { baseURL: `http://127.0.0.1:${app.port}` } })),
  webServer: selected.map(([, app]) => ({ command: `node ../server/server.js --root ${app.root} --port ${app.port}`, url: `http://127.0.0.1:${app.port}/login`, reuseExistingServer: false })),
});
