// The order service of case 27. The same image runs in every environment of the case:
// the one built by hand, the first port and the finished configuration. Nothing in here changes.
const http = require('http');
const fs = require('fs');
const { Pool } = require('pg');

// The password comes from a file if one is mounted, from the environment otherwise.
const password = process.env.DB_PASSWORD_FILE
  ? fs.readFileSync(process.env.DB_PASSWORD_FILE, 'utf8').trim()
  : process.env.DB_PASSWORD;

const pool = new Pool({
  host: process.env.DB_HOST,
  database: process.env.DB_NAME || 'shop',
  user: process.env.DB_USER || 'shop_app',
  password,
  max: 5,
});
pool.on('error', (error) => console.error(`database connection lost: ${error.message}`));

async function migrate() {
  // The tables belong to the application and travel with it. Roles, extensions and grants do not.
  for (let attempt = 1; ; attempt++) {
    try {
      await pool.query(`CREATE TABLE IF NOT EXISTS orders (
        id serial PRIMARY KEY,
        customer text NOT NULL,
        total_cents integer NOT NULL,
        created_at timestamptz NOT NULL DEFAULT now())`);
      return;
    } catch (error) {
      if (attempt === 30) throw error;
      await new Promise((resolve) => setTimeout(resolve, 1000));
    }
  }
}

function body(request) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    request.on('data', (chunk) => chunks.push(chunk));
    request.on('end', () => resolve(Buffer.concat(chunks)));
    request.on('error', reject);
  });
}

function send(response, status, value) {
  response.writeHead(status, { 'Content-Type': 'application/json' });
  response.end(JSON.stringify(value));
}

const server = http.createServer(async (request, response) => {
  const url = new URL(request.url, 'http://localhost');
  try {
    if (request.method === 'GET' && url.pathname === '/health') {
      return send(response, 200, { status: 'ok' });
    }
    if (request.method === 'GET' && url.pathname === '/orders') {
      const search = url.searchParams.get('search');
      // Search tolerates typing mistakes: "Mueler" finds "Mueller". similarity() is pg_trgm.
      const result = search
        ? await pool.query(
            `SELECT id, customer, total_cents FROM orders
              WHERE similarity(customer, $1) > 0.3 ORDER BY similarity(customer, $1) DESC, id`, [search])
        : await pool.query('SELECT id, customer, total_cents FROM orders ORDER BY id');
      return send(response, 200, result.rows);
    }
    if (request.method === 'POST' && url.pathname === '/orders') {
      const order = JSON.parse((await body(request)).toString('utf8'));
      const result = await pool.query(
        'INSERT INTO orders (customer, total_cents) VALUES ($1, $2) RETURNING id, customer, total_cents',
        [order.customer, order.total_cents]);
      return send(response, 201, result.rows[0]);
    }
    const attachment = url.pathname.match(/^\/orders\/(\d+)\/attachment$/);
    if (request.method === 'POST' && attachment) {
      // The file itself is not kept in this example: the case is about whether it arrives at all.
      const file = await body(request);
      return send(response, 201, { order: Number(attachment[1]), bytes: file.length });
    }
    if (request.method === 'GET' && url.pathname === '/whoami') {
      return send(response, 200, {
        client: request.headers['x-forwarded-for'] || null,
        host: request.headers.host || null,
      });
    }
    send(response, 404, { error: 'not found' });
  } catch (error) {
    console.error(`${request.method} ${url.pathname}: ${error.message}`);
    send(response, 500, { error: 'internal error' });
  }
});

migrate().then(() => server.listen(8080, () => console.log('shop-orders 1.4.2 listening on 8080')))
  .catch((error) => { console.error(`cannot start: ${error.message}`); process.exit(1); });

process.on('SIGTERM', () => server.close(() => process.exit(0)));
