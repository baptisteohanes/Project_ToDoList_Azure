import assert from 'node:assert/strict';
import { beforeEach, test } from 'node:test';

const listId = 'a'.repeat(32);
const settings = { insightsConnectionString: 'InstrumentationKey=k', apiBaseUrl: 'https://func-todo.azurewebsites.net/api' };
let sent;
let config;
let initializer;
let telemetry;

class FakeInsights {
  context = { telemetryTrace: { traceID: 'initial' } };
  constructor(options) { config = options.config; }
  loadAppInsights() {}
  addTelemetryInitializer(callback) { initializer = callback; }
  trackPageView(view) { sent.push({ ...view, trace: this.context.telemetryTrace.traceID }); }
  trackException(error) { sent.push(error); }
}

beforeEach(async (context) => {
  sent = [];
  config = undefined;
  globalThis.location = { origin: 'https://todo.example.com' };
  globalThis.Microsoft = { ApplicationInsights: { ApplicationInsights: FakeInsights, DistributedTracingModes: { W3C: 2 } } };
  // A new copy of the module, and so of its state, for each test.
  telemetry = await import(`../frontend/js/telemetry.js?${encodeURIComponent(context.name)}`);
});

test('nothing is reported without a connection string, or when the script is blocked', () => {
  telemetry.initTelemetry({ ...settings, insightsConnectionString: '' });
  delete globalThis.Microsoft;
  telemetry.initTelemetry(settings);
  telemetry.trackView('myday');
  telemetry.trackError(new Error('x'));
  assert.equal(config, undefined);
  assert.deepEqual(sent, []);
});

test('a failure of the monitoring does not stop the app', (context) => {
  context.mock.method(console, 'error', () => {});
  context.mock.method(FakeInsights.prototype, 'loadAppInsights', () => { throw new Error('Invalid connection string'); });
  telemetry.initTelemetry(settings);
  telemetry.trackView('myday');
  assert.deepEqual(sent, []);
});

test('only the API receives the correlation header', () => {
  telemetry.initTelemetry(settings);
  assert.equal(config.enableCorsCorrelation, true);
  assert.deepEqual(config.correlationHeaderDomains, ['func-todo.azurewebsites.net']);
});

test('a view is reported once, and each new one starts an operation', () => {
  telemetry.initTelemetry(settings);
  for (const [name, key] of [['myday'], ['myday'], ['list', 'l1'], ['list', 'l1'], ['list', 'l2']]) telemetry.trackView(name, key);
  assert.deepEqual(sent.map((view) => view.name), ['myday', 'list', 'list']);
  assert.equal(new Set(sent.map((view) => view.trace)).size, 3);
  assert.match(sent[1].trace, /^[0-9a-f]{32}$/);
});

test('invitation tokens, file names, ids and emails are removed everywhere', () => {
  telemetry.initTelemetry(settings);
  const page = `https://todo.example.com/#/join/${listId}/token`;
  const item = {
    tags: [],
    ext: { trace: { name: page } },
    baseData: {
      id: `|${listId}.0123456789abcdef.`,
      name: `POST /api/lists/${listId}/members/u${'c'.repeat(40)}`,
      target: `https://func-todo.azurewebsites.net/api/lists/${listId}/tasks/${listId}/attachments?name=salary.pdf`,
      exceptions: [{ message: 'No access for bob@contoso.com', stack: 'render@https://todo.example.com/js/app.js:50:3' }],
      duration: 12,
    },
    data: { url: page, errorSrc: `window.onerror@${page}:1:2` },
  };
  initializer(item);
  assert.equal(item.tags['ai.cloud.role'], 'todo-site');
  assert.equal(item.ext.trace.name, 'https://todo.example.com/');
  assert.deepEqual(item.baseData, {
    // Needed as is, to find the matching request of the API.
    id: `|${listId}.0123456789abcdef.`,
    name: 'POST /api/lists/{id}/members/{id}',
    target: 'https://func-todo.azurewebsites.net/api/lists/{id}/tasks/{id}/attachments',
    exceptions: [{ message: 'No access for {email}', stack: 'render@https://todo.example.com/js/app.js:50:3' }],
    duration: 12,
  });
  assert.deepEqual(item.data, { url: 'https://todo.example.com/', errorSrc: 'window.onerror@https://todo.example.com/' });
});
