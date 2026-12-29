import { h, icon, iconButton, openMenu } from './dom.js';
import { t } from './i18n.js';
import { countOpen, displayOrder, placeList, shift } from './model.js';
import { today } from './dates.js';
import { arrange, defaultList, findTask, moveTask, preference, setPreference, state } from './store.js';
import { confirmDeleteGroup, confirmLeaveOrDelete, openGroupDialog, openListDialog, openSettings, openShareDialog } from './dialogs.js';

const smartIcons = {
  myday: 'sun', important: 'star', planned: 'calendar', all: 'all', completed: 'check-circle', assigned: 'person',
};

// What is being dragged: { kind: 'task' | 'list' | 'group', id }
let dragged = null;
export const startDrag = (event, kind, id) => {
  dragged = { kind, id };
  event.dataTransfer.effectAllowed = 'move';
  event.dataTransfer.setData('text/plain', '');
  event.stopPropagation();
};
export const draggedTask = () => (dragged?.kind === 'task' ? findTask(dragged.id) : undefined);

/** Makes an element a drop target. `accepts` returns the drop action for what is dragged, or nothing. */
export function dropTarget(element, accepts) {
  const clear = () => element.classList.remove('drop-into', 'drop-before', 'drop-after');
  const placeOf = (event) => {
    const box = element.getBoundingClientRect();
    return event.clientY < box.top + box.height / 2 ? 'before' : 'after';
  };
  element.addEventListener('dragover', (event) => {
    const target = dragged && accepts(dragged, placeOf(event));
    clear();
    if (!target) return;
    event.preventDefault();
    element.classList.add(`drop-${target.hint}`);
  });
  element.addEventListener('dragleave', clear);
  element.addEventListener('drop', (event) => {
    const target = dragged && accepts(dragged, placeOf(event));
    clear();
    dragged = null;
    if (!target) return;
    event.preventDefault();
    event.stopPropagation();
    target.run();
  });
  return element;
}

const listTitle = (list) => (list.isDefault ? t('view.tasks') : list.name);

function navLink(view, label, leading, extras = []) {
  const count = view === 'completed' ? 0 : countOpen(state, view, today());
  return h('a', {
    href: `#/view/${encodeURIComponent(view)}`,
    class: 'nav-item',
    title: label,
    'aria-current': state.view === view ? 'page' : undefined,
    dataset: { key: `nav-${view}` },
    draggable: 'false',
    onclick: () => { state.sidebarOpen = false; },
  }, leading, h('span', { class: 'nav-label' }, label), extras, h('span', { class: 'nav-count' }, count > 0 ? String(count) : ''));
}

function moveListItems(list) {
  const isPeer = (other) => !other.isDefault && (other.groupId ?? null) === (list.groupId ?? null);
  const up = shift(state.lists, list.id, -1, isPeer);
  const down = shift(state.lists, list.id, 1, isPeer);
  return [
    up && { label: t('moveUp'), icon: 'up', run: () => arrange({ lists: up }) },
    down && { label: t('moveDown'), icon: 'down', run: () => arrange({ lists: down }) },
  ].filter(Boolean);
}

export function openListMenu(anchor, list) {
  openMenu(anchor, [
    ...(list.isOwner ? [
      { label: t('editList'), icon: 'edit', run: () => openListDialog(list) },
      { label: t('share'), icon: 'share', run: () => openShareDialog(list.id) },
    ] : [{ label: t('members'), icon: 'people', run: () => openShareDialog(list.id) }]),
    null,
    ...moveListItems(list),
    {
      label: t('moveToGroup'),
      icon: 'folder',
      run: () => openMenu(anchor, [
        { label: t('noGroup'), checked: !list.groupId, run: () => arrange({ lists: placeList(state, list.id, null) }) },
        ...state.groups.map((group) => ({
          label: group.name,
          checked: list.groupId === group.id,
          run: () => arrange({ lists: placeList(state, list.id, group.id) }),
        })),
      ]),
    },
    null,
    { label: t(list.isOwner ? 'deleteList' : 'leaveList'), icon: list.isOwner ? 'delete' : 'leave', danger: true, run: () => confirmLeaveOrDelete(list) },
  ]);
}

function openGroupMenu(anchor, group) {
  const up = shift(state.groups, group.id, -1);
  const down = shift(state.groups, group.id, 1);
  openMenu(anchor, [
    { label: t('newList'), icon: 'add', run: () => openListDialog(null, group.id) },
    { label: t('renameGroup'), icon: 'edit', run: () => openGroupDialog(group) },
    up && { label: t('moveUp'), icon: 'up', run: () => arrange({ groups: up }) },
    down && { label: t('moveDown'), icon: 'down', run: () => arrange({ groups: down }) },
    { label: t('deleteGroup'), icon: 'delete', danger: true, run: () => confirmDeleteGroup(group) },
  ].filter(Boolean));
}

const contextMenu = (open) => (event) => {
  event.preventDefault();
  open({ x: event.clientX, y: event.clientY });
};

const dropTaskOn = (list) => {
  const task = draggedTask();
  return task && task.listId !== list.id ? { hint: 'into', run: () => moveTask(task, list.id) } : null;
};

function listItem(list) {
  const leading = list.icon ? h('span', { class: 'emoji', 'aria-hidden': 'true' }, list.icon) : icon('list');
  const shared = list.members.length > 1
    ? [h('span', { class: 'nav-shared', title: t('shared') }, icon('people'), h('span', { class: 'visually-hidden' }, t('shared')))]
    : [];
  const row = h('li', {
    class: 'nav-row',
    draggable: 'true',
    ondragstart: (event) => startDrag(event, 'list', list.id),
    oncontextmenu: contextMenu((point) => openListMenu(point, list)),
  },
  navLink(list.id, listTitle(list), leading, shared),
  iconButton('more', t('options', { name: list.name }), {
    class: 'nav-more', dataset: { key: `more-${list.id}` }, onclick: (event) => openListMenu(event.currentTarget, list),
  }));
  return dropTarget(row, (item, place) => {
    if (item.kind === 'task') return dropTaskOn(list);
    if (item.kind !== 'list' || item.id === list.id) return null;
    return {
      hint: place,
      run: () => {
        const peers = displayOrder(state).filter((other) => (other.groupId ?? null) === (list.groupId ?? null) && other.id !== item.id);
        const before = place === 'before' ? list : peers[peers.indexOf(list) + 1];
        arrange({ lists: placeList(state, item.id, list.groupId ?? null, before?.id) });
      },
    };
  });
}

function groupSection(group, lists) {
  const collapsed = preference('collapsedGroups', []);
  const open = !collapsed.includes(group.id);
  const toggle = () => setPreference('collapsedGroups', open ? [...collapsed, group.id] : collapsed.filter((id) => id !== group.id));
  const header = h('div', {
    class: 'nav-row group-row',
    draggable: 'true',
    ondragstart: (event) => startDrag(event, 'group', group.id),
    oncontextmenu: contextMenu((point) => openGroupMenu(point, group)),
  },
  h('button', { type: 'button', class: 'nav-item', 'aria-expanded': String(open), dataset: { key: `group-${group.id}` }, onclick: toggle },
    h('span', { class: 'nav-label' }, group.name), icon(open ? 'chevron-down' : 'chevron-right')),
  iconButton('more', t('options', { name: group.name }), {
    class: 'nav-more', dataset: { key: `more-${group.id}` }, onclick: (event) => openGroupMenu(event.currentTarget, group),
  }));
  dropTarget(header, (item, place) => {
    if (item.kind === 'list') return { hint: 'into', run: () => arrange({ lists: placeList(state, item.id, group.id) }) };
    if (item.kind !== 'group' || item.id === group.id) return null;
    return {
      hint: place,
      run: () => {
        const moved = state.groups.find((other) => other.id === item.id);
        const groups = state.groups.filter((other) => other !== moved);
        groups.splice(groups.indexOf(group) + (place === 'after' ? 1 : 0), 0, moved);
        arrange({ groups });
      },
    };
  });
  return h('li', { class: 'nav-group' }, header, open && lists.length > 0 && h('ul', {}, lists.map(listItem)));
}

export function renderSidebar() {
  const lists = displayOrder(state);
  const tasksList = defaultList();
  return h('nav', { class: `sidebar ${state.sidebarOpen ? 'open' : ''}`, 'aria-label': t('menu') },
    h('div', { class: 'sidebar-top' },
      h('span', { class: 'user', title: state.user.email ?? '' }, h('span', { class: 'avatar', 'aria-hidden': 'true' }, initials(state.user.name)), h('span', { class: 'user-name' }, state.user.name)),
      iconButton('settings', t('settings'), { dataset: { key: 'settings' }, onclick: openSettings })),
    h('div', { class: 'sidebar-scroll', dataset: { scroll: 'sidebar' } },
      h('ul', {},
        Object.entries(smartIcons).map(([view, name]) => h('li', { class: 'nav-row' }, navLink(view, t(`view.${view}`), icon(name)))),
        tasksList && dropTarget(h('li', { class: 'nav-row' }, navLink(tasksList.id, t('view.tasks'), icon('home'))), () => dropTaskOn(tasksList))),
      h('hr'),
      h('ul', {},
        state.groups.map((group) => groupSection(group, lists.filter((list) => list.groupId === group.id))),
        lists.filter((list) => !list.groupId).map(listItem))),
    h('div', { class: 'sidebar-bottom' },
      h('button', { type: 'button', class: 'nav-item accent', dataset: { key: 'new-list' }, onclick: () => openListDialog() }, icon('add'), h('span', { class: 'nav-label' }, t('newList'))),
      iconButton('folder-add', t('newGroup'), { class: 'accent', dataset: { key: 'new-group' }, onclick: () => openGroupDialog() })));
}

export const initials = (name) => name.split(/\s+/).filter(Boolean).slice(0, 2).map((word) => word[0].toUpperCase()).join('');
