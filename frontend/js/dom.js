// Small DOM helpers. Text always goes through text nodes, never innerHTML.
import { t } from './i18n.js';

export function h(tag, props, ...children) {
  const element = document.createElement(tag);
  for (const [name, value] of Object.entries(props ?? {})) {
    if (value === undefined || value === null || value === false) continue;
    if (name.startsWith('on')) element.addEventListener(name.slice(2), value);
    else if (name === 'class') element.className = value;
    else if (name === 'dataset') Object.assign(element.dataset, value);
    else if (name === 'value') continue;
    else element.setAttribute(name, value === true ? '' : value);
  }
  element.append(...children.flat(Infinity).filter((child) => child !== null && child !== undefined && child !== false));
  // Set last: a <select> only accepts a value once its options exist.
  if (props && props.value !== undefined && props.value !== null) element.value = props.value;
  return element;
}

export function icon(name, className = '') {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('class', `icon ${className}`);
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS('http://www.w3.org/2000/svg', 'use');
  use.setAttribute('href', `/vendor/icons.svg#${name}`);
  svg.append(use);
  return svg;
}

export const iconButton = (name, label, props = {}) =>
  h('button', { type: 'button', title: label, 'aria-label': label, ...props, class: `icon-button ${props.class ?? ''}` }, icon(name));

export const select = (props, options) =>
  h('select', props, options.map(([value, label]) => h('option', { value }, label)));

export const field = (label, control) => h('label', { class: 'field' }, h('span', { class: 'field-label' }, label), control);

/**
 * Date input that reports a date once it is complete: right away from the picker, on leaving when typed,
 * since browsers also report every intermediate value ("0002", "0020"…) while a year is typed.
 */
export function dateInput(props, commit) {
  let typing = false;
  let committed = props.value ?? '';
  const save = (value) => {
    if (value === committed) return;
    committed = value;
    commit(value);
  };
  return h('input', {
    type: 'date',
    max: '9999-12-31',
    ...props,
    onkeydown: (event) => {
      typing = true;
      if (event.key === 'Enter') save(event.target.value);
    },
    onpointerdown: () => { typing = false; },
    onchange: (event) => { if (!typing) save(event.target.value); },
    onblur: (event) => save(event.target.value),
  });
}

export function toast(message, kind = 'info') {
  const element = h('div', { class: `toast ${kind}` }, message);
  document.getElementById('toasts').append(element);
  setTimeout(() => element.remove(), kind === 'error' ? 7000 : 3000);
}

/**
 * Opens a menu next to an element.
 * @param {Element | { x: number, y: number }} anchor
 * @param {({ label: string, icon?: string, swatch?: string, checked?: boolean, danger?: boolean, run: Function } | null)[]} items
 *   null draws a separator.
 */
export function openMenu(anchor, items) {
  document.querySelector('.menu')?.hidePopover();
  const opener = document.activeElement;
  const hasChecks = items.some((item) => item?.checked !== undefined);
  const menu = h('div', { class: 'menu', role: 'menu', popover: 'auto' }, items.map((item) => (item
    ? h('button', {
      type: 'button',
      role: item.checked === undefined ? 'menuitem' : 'menuitemradio',
      'aria-checked': item.checked === undefined ? undefined : String(item.checked),
      class: item.danger ? 'danger' : '',
      onclick: () => {
        menu.hidePopover();
        item.run();
      },
    },
    hasChecks && (item.checked ? icon('check') : h('span', { class: 'icon' })),
    item.icon && icon(item.icon),
    item.swatch && h('span', { class: `swatch ${item.swatch}` }),
    h('span', {}, item.label))
    : h('hr'))));

  menu.addEventListener('keydown', (event) => {
    const buttons = [...menu.querySelectorAll('button')];
    const index = buttons.indexOf(document.activeElement);
    const next = { ArrowDown: index + 1, ArrowUp: index - 1, Home: 0, End: -1 }[event.key];
    if (next === undefined) return;
    event.preventDefault();
    buttons.at(next % buttons.length).focus();
  });
  menu.addEventListener('toggle', (event) => {
    if (event.newState !== 'closed') return;
    if (menu.contains(document.activeElement) || document.activeElement === document.body) opener?.focus?.();
    menu.remove();
  });

  document.body.append(menu);
  menu.showPopover();
  const box = anchor instanceof Element ? anchor.getBoundingClientRect() : { left: anchor.x, right: anchor.x, top: anchor.y, bottom: anchor.y };
  const margin = 8;
  const below = box.bottom + 4 + menu.offsetHeight + margin <= innerHeight;
  menu.style.left = `${Math.max(margin, Math.min(box.left, innerWidth - menu.offsetWidth - margin))}px`;
  menu.style.top = `${below ? box.bottom + 4 : Math.max(margin, box.top - menu.offsetHeight - 4)}px`;
  menu.querySelector('button')?.focus();
}

/**
 * Opens a modal dialog.
 * @param {{ title: string, body: Node[], submit?: { label: string, danger?: boolean, run: (form: FormData) => Promise<void> | void } }} options
 *   `run` keeps the dialog open when it throws.
 * @returns {{ element: HTMLDialogElement, close: Function }}
 */
export function openDialog({ title, body, submit }) {
  const button = submit && h('button', { type: 'submit', class: submit.danger ? 'primary danger' : 'primary' }, submit.label);
  const form = h('form', {
    onsubmit: async (event) => {
      event.preventDefault();
      if (!submit) return;
      button.disabled = true;
      try {
        await submit.run(new FormData(form));
        dialog.close();
      } catch (error) {
        toast(error.message, 'error');
      } finally {
        button.disabled = false;
      }
    },
  },
  h('h2', {}, title),
  h('div', { class: 'dialog-body' }, body),
  h('div', { class: 'dialog-actions' },
    button,
    h('button', { type: 'button', onclick: () => dialog.close() }, submit ? t('cancel') : t('close'))));
  const dialog = h('dialog', { 'aria-label': title, onclose: () => dialog.remove() }, form);
  document.body.append(dialog);
  dialog.showModal();
  return { element: dialog, close: () => dialog.close() };
}

export const confirmDialog = (message, label, run) =>
  openDialog({ title: label, body: [h('p', {}, message)], submit: { label, danger: true, run } });
