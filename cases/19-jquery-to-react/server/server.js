// One small server for every version of the application: it serves the files and the API they all call.
//   node server/server.js --root before/app --port 4311 [--vendor before/node_modules]
// It behaves like the backend such a page usually has: it reads form-encoded bodies, wants a CSRF token on
// every change, and tells a request made by script from a page navigation by the X-Requested-With header.
// The data lives in memory and POST /api/_reset puts it back, so every test starts from the same state.
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');

const args = Object.fromEntries(process.argv.slice(2).reduce((pairs, value, i, all) => (value.startsWith('--') ? [...pairs, [value.slice(2), all[i + 1]]] : pairs), []));
const root = path.resolve(args.root);
const vendor = args.vendor ? path.resolve(args.vendor) : null;
const port = Number(args.port);
const CSRF = 'token-123';

const seed = () => [
  { id: 1, customer: 'Anna Schmidt', express: false, note: 'Ring twice.\nBack entrance.', lines: [{ sku: 'A-100', qty: 2, price: 499.5 }, { sku: 'B-220', qty: 1, price: 250.5 }] },
  { id: 2, customer: 'Bernd Meier', express: true, note: '<b>Fragile</b> <img src=x onerror="window.hacked=true">', lines: [{ sku: 'C-300', qty: 4, price: 22.25 }] },
  { id: 3, customer: 'Anja Roth', express: false, note: '', lines: [{ sku: 'D-410', qty: 0.5, price: 698.01 }] },
];
let orders = seed();
let log = [];
let sessionExpired = false;

// The total is sent as it comes out of the multiplication. Rounding for display is the page's job.
const withTotal = (order) => ({ ...order, total: order.lines.reduce((sum, line) => sum + line.qty * line.price, 0) });

const types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json', '.svg': 'image/svg+xml', '.ico': 'image/x-icon' };
const json = (response, status, body) => { response.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' }); response.end(JSON.stringify(body)); };
const read = (request) => new Promise((resolve) => { let text = ''; request.on('data', (chunk) => (text += chunk)); request.on('end', () => resolve(text)); });
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// customer=Anna&lines[0][sku]=A-100 becomes { customer: 'Anna', lines: { 0: { sku: 'A-100' } } }.
// Any other content type gives no fields at all, the way $_POST or Request.Form stay empty for a JSON body.
function formFields(request, text) {
  const fields = {};
  if (!(request.headers['content-type'] ?? '').startsWith('application/x-www-form-urlencoded')) return fields;
  for (const [name, value] of new URLSearchParams(text)) {
    const keys = name.split(/\[|\]\[|\]/).filter((key, i) => i === 0 || key !== '');
    let target = fields;
    keys.slice(0, -1).forEach((key) => (target = target[key] ??= {}));
    target[keys.at(-1)] = value;
  }
  return fields;
}

http.createServer(async (request, response) => {
  const url = new URL(request.url, 'http://localhost');

  if (url.pathname.startsWith('/api/')) {
    if (url.pathname === '/api/_reset') { orders = seed(); log = []; sessionExpired = false; return json(response, 200, {}); }
    if (url.pathname === '/api/_expire') { sessionExpired = true; return json(response, 200, {}); }
    if (url.pathname === '/api/_log') return json(response, 200, log);

    const text = await read(request);
    const fields = formFields(request, text);
    const fromScript = request.headers['x-requested-with'] === 'XMLHttpRequest';
    log.push({ method: request.method, url: request.url, csrf: request.headers['x-csrf-token'] ?? null, fromScript, fields });

    // No session: a script gets 401, a browser navigation is sent to the sign-in page.
    if (sessionExpired) {
      if (fromScript) return json(response, 401, { error: 'Session expired' });
      response.writeHead(302, { Location: '/login' });
      return response.end();
    }
    if (request.method !== 'GET' && request.headers['x-csrf-token'] !== CSRF) return json(response, 403, { error: 'CSRF token missing' });

    const one = url.pathname.match(/^\/api\/orders\/(\d+)$/);
    if (url.pathname === '/api/orders' && request.method === 'GET') {
      const q = (url.searchParams.get('q') ?? '').toLowerCase();
      if (q.length === 1) await wait(400);   // a one-letter search matches a lot and takes longer
      return json(response, 200, orders.filter((order) => order.customer.toLowerCase().includes(q)).map(withTotal));
    }
    if (url.pathname === '/api/orders' && request.method === 'POST') {
      await wait(150);
      const lines = Object.values(fields.lines ?? {}).map((line) => ({ sku: line.sku ?? '', qty: Number(line.qty), price: Number(line.price) }));
      const errors = {};
      if (!(fields.customer ?? '').trim()) errors.customer = 'Customer is required';
      if (!lines.some((line) => line.sku && line.qty > 0)) errors.lines = 'At least one line with an article and a quantity';
      if (Object.keys(errors).length) return json(response, 422, { errors });
      const order = { id: Math.max(0, ...orders.map((o) => o.id)) + 1, customer: fields.customer.trim(), express: fields.express === '1', note: fields.note ?? '', lines };
      orders.push(order);
      return json(response, 201, withTotal(order));
    }
    if (one && request.method === 'DELETE') {
      orders = orders.filter((order) => order.id !== Number(one[1]));
      response.writeHead(204);
      return response.end();
    }
    return json(response, 404, { error: 'Not found' });
  }

  if (url.pathname === '/login') {
    response.writeHead(200, { 'Content-Type': types['.html'] });
    return response.end('<!DOCTYPE html><title>Sign in</title><h1 data-test="login">Sign in</h1>');
  }

  // Static files. The page itself is "rendered" with the CSRF token of the session in a meta tag.
  let file = path.join(root, decodeURIComponent(url.pathname));
  if (vendor && url.pathname.startsWith('/vendor/')) file = path.join(vendor, decodeURIComponent(url.pathname.slice('/vendor/'.length)));
  if (!file.startsWith(root) && !(vendor && file.startsWith(vendor))) file = path.join(root, 'index.html');
  if (!fs.existsSync(file) || fs.statSync(file).isDirectory()) file = path.join(root, 'index.html');
  response.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream' });
  if (path.basename(file) === 'index.html') return response.end(fs.readFileSync(file, 'utf8').replace('__CSRF__', CSRF));
  fs.createReadStream(file).pipe(response);
}).listen(port, '127.0.0.1', () => console.log(`serving ${root} on http://127.0.0.1:${port}`));
