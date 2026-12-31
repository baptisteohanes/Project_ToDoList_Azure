import { initApi } from './api.js';
import { initAuth, isDevAuth, signIn } from './auth.js';
import { today } from './dates.js';
import { h, toast } from './dom.js';
import { initLanguage, t } from './i18n.js';
import { smartViews } from './model.js';
import { changed, findList, onChange, refresh, state } from './store.js';
import { renderSidebar } from './sidebar.js';
import { renderDetails } from './details.js';
import { renderView, resetDraft } from './view.js';
import { openJoinDialog } from './dialogs.js';
import { initTelemetry, trackError, trackView } from './telemetry.js';

const root = document.getElementById('app');
const sharedRefreshInterval = 60_000;

let environment;

/** Name of the app, with the environment it is deployed to, such as "To Do (Dev)". */
const appName = () => environment ? `${t('appName')} (${environment})` : t('appName');

// Redrawing in the middle of a click, a drag or an accented character would interrupt it: wait for the end.
const gestures = new Set();
let redrawAfterGesture = false;

function watchGestures() {
  const begin = (name) => () => gestures.add(name);
  const end = (name) => () => setTimeout(() => {
    gestures.delete(name);
    if (gestures.size > 0 || !redrawAfterGesture) return;
    redrawAfterGesture = false;
    changed();
  });
  for (const [name, starts, ends] of [
    ['pointer', ['pointerdown'], ['pointerup', 'pointercancel']],
    ['drag', ['dragstart'], ['dragend']],
    ['composition', ['compositionstart'], ['compositionend']],
  ]) {
    starts.forEach((event) => addEventListener(event, begin(name), true));
    ends.forEach((event) => addEventListener(event, end(name), true));
  }
}

/** Redraws everything, keeping focus, text being typed and scroll positions. */
function render() {
  if (!state.user) return;
  if (gestures.size > 0) {
    redrawAfterGesture = true;
    return;
  }

  // The address decides the view; a list that is gone, or not loaded yet, falls back to My Day.
  const requested = decodeURIComponent(location.hash.match(/^#\/view\/(.+)$/)?.[1] ?? 'myday');
  state.view = smartViews.includes(requested) || findList(requested) ? requested : 'myday';
  trackView(findList(state.view) ? 'list' : state.view, state.view);

  const focused = document.activeElement;
  const key = root.contains(focused) ? focused.dataset.key : undefined;
  const typed = focused.matches('input:not([type=date]), textarea')
    ? { value: focused.value, start: focused.selectionStart, end: focused.selectionEnd } : null;
  const scrolls = new Map([...root.querySelectorAll('[data-scroll]')].map((element) => [element.dataset.scroll, element.scrollTop]));

  root.replaceChildren(h('div', { class: 'shell' },
    renderSidebar(),
    state.sidebarOpen && h('div', { class: 'backdrop', onclick: () => { state.sidebarOpen = false; changed(); } }),
    renderView(),
    renderDetails()));

  for (const element of root.querySelectorAll('[data-scroll]')) element.scrollTop = scrolls.get(element.dataset.scroll) ?? 0;
  const next = key && root.querySelector(`[data-key="${CSS.escape(key)}"]`);
  if (next) {
    // The add box is emptied on purpose once a task is sent.
    if (typed && !key.startsWith('add-')) next.value = typed.value;
    next.focus({ preventScroll: true });
    if (typed) next.setSelectionRange(Math.min(typed.start, next.value.length), Math.min(typed.end, next.value.length));
  }
  document.title = `${root.querySelector('h1 span:last-child').textContent} — ${appName()}`;
}

function showMessage(...content) {
  root.replaceChildren(h('main', { class: 'welcome' }, h('div', { class: 'welcome-card' },
    h('img', { src: '/favicon.svg', alt: '', width: 56, height: 56 }), h('h1', {}, appName()), content)));
}

function showSignIn() {
  trackView('signIn');
  const input = isDevAuth() && h('input', { required: true, maxlength: 50, 'aria-label': t('name'), value: 'Alice' });
  showMessage(
    h('p', { class: 'secondary' }, t(isDevAuth() ? 'signInDev' : 'signInHint')),
    h('form', {
      onsubmit: (event) => {
        event.preventDefault();
        signIn(input?.value).catch((error) => toast(error.message, 'error'));
      },
    }, input, h('button', { type: 'submit', class: 'primary' }, t('signIn'))));
}

function openInvitation() {
  const [, listId, token] = location.hash.match(/^#\/join\/([^/]+)\/([^/]+)$/) ?? [];
  if (!token) return;
  history.replaceState(null, '', '#/view/myday');
  openJoinDialog({ listId, token });
}

function navigate() {
  openInvitation();
  state.selectedTaskId = null;
  state.sidebarOpen = false;
  resetDraft();
  changed();
}

/** Picks up changes made elsewhere, without disturbing someone who is typing or choosing. */
function refreshQuietly() {
  if (document.hidden || document.querySelector('dialog, .menu') || document.activeElement?.matches('input, textarea, select')) return;
  refresh().catch(() => {});
}

async function start() {
  initLanguage();
  showMessage(h('p', { class: 'secondary' }, t('loading')));
  try {
    const config = await (await fetch('/config.json', { cache: 'no-store' })).json();
    environment = config.environment;
    document.title = appName();
    initTelemetry(config);
    initApi(config.apiBaseUrl);
    const status = await initAuth(config);
    if (status === 'notConfigured') {
      showMessage(h('p', {}, t('notConfigured')));
      return;
    }

    if (status === 'signedOut') {
      showSignIn();
      return;
    }

    watchGestures();
    onChange(render);
    await refresh();
  } catch (error) {
    console.error(error);
    trackError(error);
    showMessage(h('p', {}, error.message), h('button', { type: 'button', class: 'primary', onclick: () => location.reload() }, t('retry')));
    return;
  }

  openInvitation();
  addEventListener('hashchange', navigate);
  addEventListener('focus', refreshQuietly);
  let day = today();
  setInterval(() => {
    if (day !== today()) {
      day = today();
      changed();
    }
    if (state.lists.some((list) => list.members.length > 1)) refreshQuietly();
  }, sharedRefreshInterval);
}

start();
