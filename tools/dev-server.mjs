// Serves frontend/ with its production headers and forwards /api to the local Functions host.
import { createServer, request } from 'node:http';
import { readFile } from 'node:fs/promises';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../frontend/', import.meta.url));
const port = Number(process.env.PORT ?? 4280);
const apiPort = Number(process.env.API_PORT ?? 7071);
const types = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css',
  '.svg': 'image/svg+xml', '.json': 'application/json',
};
const { globalHeaders } = JSON.parse(await readFile(join(root, 'staticwebapp.config.json'), 'utf8'));

createServer(async (req, res) => {
  const { pathname } = new URL(req.url, 'http://localhost');
  if (pathname.startsWith('/api/')) {
    const upstream = request({ port: apiPort, path: req.url, method: req.method, headers: req.headers }, (reply) => {
      res.writeHead(reply.statusCode, reply.headers);
      reply.pipe(res);
    });
    upstream.on('error', () => res.writeHead(502).end());
    req.pipe(upstream);
    return;
  }

  if (pathname === '/config.json') {
    res.writeHead(200, { 'Content-Type': types['.json'] }).end(JSON.stringify({ auth: 'dev', apiBaseUrl: '/api' }));
    return;
  }

  try {
    const file = join(root, normalize(pathname === '/' ? '/index.html' : decodeURIComponent(pathname)));
    if (!file.startsWith(root)) throw new Error('Outside the site');
    const body = await readFile(file);
    res.writeHead(200, { ...globalHeaders, 'Content-Type': types[extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-cache' }).end(body);
  } catch {
    res.writeHead(404).end('Not found');
  }
}).listen(port, '127.0.0.1', () => console.log(`http://localhost:${port}`));
