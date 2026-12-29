// The central column: header, add box and tasks of the current view.
import { dueBucket, parseIso, today } from './dates.js';
import { dateInput, h, icon, iconButton, openMenu, select } from './dom.js';
import { formatDate, t } from './i18n.js';
import { groupTasks, isInMyDay, orderBetween, smartViews, sortTasks, suggestTasks, tasksInView } from './model.js';
import { changed, createTask, defaultList, findList, preference, setMyDay, setPreference, state, updateTask } from './store.js';
import { setViewPreference, taskTypes, viewPreference } from './dialogs.js';
import { draggedTask, dropTarget, openListMenu, startDrag } from './sidebar.js';

const isSmart = (view) => smartViews.includes(view);
const viewIcons = { myday: 'sun', important: 'star', planned: 'calendar', all: 'all', completed: 'check-circle', assigned: 'person' };
export const listName = (list) => (list.isDefault ? t('view.tasks') : list.name);

export function formatDue(iso) {
  const bucket = dueBucket(iso, today());
  if (bucket === 'today' || bucket === 'tomorrow') return t(`due.${bucket}`);
  const date = parseIso(iso);
  const sameYear = date.getFullYear() === new Date().getFullYear();
  return formatDate(date, { weekday: 'short', day: 'numeric', month: 'short', year: sameYear ? undefined : 'numeric' });
}

export const checkButton = (task, scope) => iconButton(
  task.completed ? 'check-circle-filled' : 'circle',
  t(task.completed ? 'reopen' : 'complete', { name: task.title }),
  { class: `check ${task.completed ? 'on' : ''}`, dataset: { key: `${scope}-check-${task.id}` }, onclick: () => updateTask(task, { completed: !task.completed }) },
);

export const starButton = (task, scope) => iconButton(
  task.important ? 'star-filled' : 'star',
  t(task.important ? 'unstar' : 'star', { name: task.title }),
  { class: `star ${task.important ? 'on' : ''}`, dataset: { key: `${scope}-star-${task.id}` }, onclick: () => updateTask(task, { important: !task.important }) },
);

export const categoriesOf = (task) => state.categories.filter((category) => task.categoryIds.includes(category.id));

function dueLabel(task) {
  const overdue = !task.completed && dueBucket(task.dueDate, today()) === 'overdue';
  return h('span', { class: overdue ? 'meta overdue' : 'meta' }, icon(task.taskType === 'deadline' ? 'clock' : 'calendar'), formatDue(task.dueDate));
}

function taskMeta(task, grid) {
  const list = findList(task.listId);
  const assignee = list?.members.find((member) => member.userId === task.assigneeId);
  return [
    isSmart(state.view) && list && h('span', { class: 'meta' }, listName(list)),
    state.view !== 'myday' && isInMyDay(state, task, today()) && h('span', { class: 'meta' }, icon('sun'), t('view.myday')),
    task.taskType === 'shopping' && h('span', { class: 'meta' }, icon('cart'), task.quantity ?? t('type.shopping')),
    !grid && task.dueDate && dueLabel(task),
    assignee && h('span', { class: 'meta' }, icon('person'), assignee.name),
    task.note && h('span', { class: 'meta', title: t('note') }, icon('note'), h('span', { class: 'visually-hidden' }, t('note'))),
    task.attachments.length > 0 && h('span', { class: 'meta', title: t('files') }, icon('attach'), String(task.attachments.length)),
    categoriesOf(task).map((category) => h('span', { class: `chip ${category.color}` }, category.name)),
  ].flat().filter(Boolean);
}

function taskRow(task, siblings, grid) {
  const select = () => {
    state.selectedTaskId = task.id;
    changed();
  };
  const meta = taskMeta(task, grid);
  const row = h('li', {
    class: `task ${task.completed ? 'done' : ''} ${state.selectedTaskId === task.id ? 'selected' : ''}`,
    draggable: 'true',
    ondragstart: (event) => startDrag(event, 'task', task.id),
  },
  checkButton(task, 'row'),
  h('button', { type: 'button', class: 'task-open', dataset: { key: `open-${task.id}` }, onclick: select },
    h('span', { class: 'task-title' }, task.title),
    meta.length > 0 && h('span', { class: 'task-meta' }, meta)),
  grid && h('span', { class: 'task-due' }, task.dueDate && dueLabel(task)),
  starButton(task, 'row'));

  // Reordering by hand only makes sense when that order is the one displayed.
  if (siblings) {
    dropTarget(row, (item, place) => {
      const moved = draggedTask();
      if (!moved || moved === task || !siblings.includes(moved)) return null;
      return {
        hint: place,
        run: () => {
          const others = siblings.filter((other) => other !== moved);
          const index = others.indexOf(task) + (place === 'after' ? 1 : 0);
          updateTask(moved, { order: orderBetween(others[index - 1], others[index]) });
        },
      };
    });
  }

  return row;
}

const sectionLabel = (groupBy, key) => ({
  list: () => listName(findList(key)),
  category: () => state.categories.find((category) => category.id === key)?.name ?? t('noCategory'),
  due: () => t(`due.${key}`),
  type: () => t(`type.${key}`),
}[groupBy]());

function section(id, label, tasks, content) {
  const collapsed = preference('collapsedSections', {});
  const open = !collapsed[id];
  return h('section', {},
    h('button', {
      type: 'button',
      class: 'section-toggle',
      'aria-expanded': String(open),
      dataset: { key: `section-${id}` },
      onclick: () => setPreference('collapsedSections', { ...collapsed, [id]: open }),
    }, icon(open ? 'chevron-down' : 'chevron-right'), label, h('span', { class: 'secondary' }, String(tasks.length))),
    open && content());
}

// What is typed in the add box, kept across renders.
let draft = {};

/** What is typed in the add box, completed with the defaults of the view and list. */
function resolveDraft(view) {
  const list = findList(draft.listId) ?? (isSmart(view) ? defaultList() : findList(view));
  return {
    listId: list.id,
    taskType: draft.taskType ?? list.defaultTaskType,
    dueDate: draft.dueDate ?? (view === 'planned' ? today() : ''),
  };
}

function addBox(view) {
  const { listId, taskType, dueDate } = resolveDraft(view);

  const submit = async (event) => {
    event.preventDefault();
    const title = (draft.title ?? '').trim();
    if (!title) return;
    const current = resolveDraft(view);
    const fields = {
      ...current,
      title,
      dueDate: current.dueDate || null,
      quantity: current.taskType === 'shopping' ? draft.quantity || null : null,
      important: view === 'important',
      assigneeId: view === 'assigned' ? state.user.id : null,
    };
    const sent = draft;
    // Keeps the choices, so several similar tasks can be typed in a row.
    draft = { ...draft, title: '', quantity: '' };
    changed();
    if (!await createTask(fields, view === 'myday')) {
      draft = { ...sent };
      changed();
    }
  };

  const choose = (name) => (event) => {
    draft = { ...draft, [name]: event.target.value };
    changed();
  };
  const addButton = h('button', { type: 'submit', class: 'primary', disabled: !draft.title?.trim() }, t('add'));
  return h('form', {
    class: 'add-box',
    onsubmit: submit,
    onfocusin: () => {
      if (draft.open) return;
      draft = { ...draft, open: true };
      changed();
    },
  },
  h('div', { class: 'add-line' },
    icon('add', 'accent'),
    h('input', {
      class: 'add-title', maxlength: 500, placeholder: t('addTask'), 'aria-label': t('addTask'), autocomplete: 'off', enterkeyhint: 'done',
      value: draft.title ?? '', dataset: { key: 'add-title' }, oninput: (event) => {
        draft.title = event.target.value;
        addButton.disabled = !draft.title.trim();
      },
    }),
    addButton),
  draft.open && h('div', { class: 'add-options' },
    h('label', {}, h('span', {}, t('list')), select({ value: listId, dataset: { key: 'add-list' }, onchange: choose('listId') }, state.lists.map((list) => [list.id, listName(list)]))),
    h('label', {}, h('span', {}, t('type')), select({ value: taskType, dataset: { key: 'add-type' }, onchange: choose('taskType') }, taskTypes())),
    taskType === 'shopping' && h('label', {}, h('span', {}, t('quantity')), h('input', { maxlength: 50, size: 8, value: draft.quantity ?? '', dataset: { key: 'add-quantity' }, oninput: (event) => { draft.quantity = event.target.value; } })),
    h('label', {}, h('span', {}, t('dueDate')), dateInput({ required: taskType === 'deadline', value: dueDate, dataset: { key: 'add-due' } }, (value) => { draft.dueDate = value; }))));
}

export const resetDraft = () => {
  draft = {};
};

function header(view, list) {
  const title = list ? listName(list) : t(`view.${view}`);
  const leading = list?.icon ? h('span', { class: 'emoji' }, list.icon) : icon(list ? (list.isDefault ? 'home' : 'list') : viewIcons[view]);
  const grid = preference('layout', 'grid') === 'grid';
  const tab = (value, label, name) => h('button', {
    type: 'button', class: 'tab', 'aria-pressed': String(grid === (value === 'grid')), dataset: { key: `layout-${value}` }, onclick: () => setPreference('layout', value),
  }, icon(name), h('span', {}, label));
  const choose = (name, options, selected) => (event) => openMenu(event.currentTarget, options.map((option) => ({
    label: t(`${name}.${option}`), checked: option === selected, run: () => setViewPreference(view, name, option),
  })));
  const sort = viewPreference(view, 'sort', 'manual');
  const groupBy = viewPreference(view, 'groupBy', 'none');
  const groupings = ['none', 'list', 'category', 'due', 'type'].filter((option) => option !== 'list' || isSmart(view));
  const tool = (key, name, label, active, onclick) => h('button', {
    type: 'button', class: `tool ${active ? 'on' : ''}`, title: label, dataset: { key }, onclick,
  }, icon(name), h('span', {}, label));

  return h('header', { class: 'view-header' },
    iconButton('menu', t('menu'), { class: 'menu-button', dataset: { key: 'menu' }, onclick: () => { state.sidebarOpen = true; changed(); } }),
    h('div', { class: 'view-title' },
      h('h1', {}, leading, h('span', {}, title)),
      view === 'myday' && h('div', { class: 'secondary' }, formatDate(new Date(), { weekday: 'long', day: 'numeric', month: 'long' }))),
    list && !list.isDefault && iconButton('more', t('options', { name: list.name }), { dataset: { key: 'view-more' }, onclick: (event) => openListMenu(event.currentTarget, list) }),
    h('div', { class: 'tabs' }, tab('grid', t('layoutGrid'), 'grid'), tab('list', t('layoutList'), 'rows')),
    h('div', { class: 'tools' },
      view !== 'completed' && tool('sort', 'sort', sort === 'manual' ? t('sort') : t(`sort.${sort}`), sort !== 'manual', choose('sort', ['manual', 'importance', 'due', 'alpha', 'created'], sort)),
      tool('group', 'group', groupBy === 'none' ? t('groupBy') : t(`groupBy.${groupBy}`), groupBy !== 'none', choose('groupBy', groupings, groupBy)),
      view === 'myday' && tool('suggestions', 'bulb', t('suggestions'), state.suggestionsOpen, () => { state.suggestionsOpen = !state.suggestionsOpen; changed(); })));
}

function suggestionsPanel() {
  const sections = suggestTasks(state, today());
  return h('section', { class: 'suggestions', 'aria-label': t('suggestions') },
    h('h2', {}, t('suggestions')),
    sections.length === 0 && h('p', { class: 'secondary' }, t('noSuggestions')),
    sections.map(({ key, tasks }) => [h('h3', {}, t(`suggest.${key}`)), h('ul', {}, tasks.map((task) => h('li', {},
      h('div', {}, h('div', {}, task.title), h('div', { class: 'secondary' }, listName(findList(task.listId)), task.dueDate && ` · ${formatDue(task.dueDate)}`)),
      iconButton('add', `${t('addToMyDay')} — ${task.title}`, { onclick: () => setMyDay(task, true) }))))]));
}

export function renderView() {
  const { view } = state;
  const list = isSmart(view) ? null : findList(view);
  const now = today();
  const grid = preference('layout', 'grid') === 'grid';
  const sort = view === 'completed' ? 'completed' : viewPreference(view, 'sort', 'manual');
  const groupBy = viewPreference(view, 'groupBy', 'none');
  const tasks = sortTasks(tasksInView(state, view, now), sort);
  const open = view === 'completed' ? tasks : tasks.filter((task) => !task.completed);
  const done = view === 'completed' ? [] : sortTasks(tasks.filter((task) => task.completed), 'completed');
  const rows = (items, siblings) => h('ul', { class: `tasks ${grid ? 'grid' : 'cards'}` }, items.map((task) => taskRow(task, siblings, grid)));

  return h('main', { class: 'view' },
    header(view, list),
    h('div', { class: 'view-scroll', dataset: { scroll: `view-${view}` } },
      view !== 'completed' && addBox(view),
      view === 'myday' && state.suggestionsOpen && suggestionsPanel(),
      grid && open.length > 0 && h('div', { class: 'columns', 'aria-hidden': 'true' }, h('span', {}, t('title')), h('span', {}, t('dueDate')), h('span', {}, t('importance'))),
      groupTasks(open, groupBy, state, now).map(({ key, tasks: items }) => (key
        ? section(`${groupBy}-${key}`, sectionLabel(groupBy, key), items, () => rows(items, null))
        : rows(items, sort === 'manual' ? items : null))),
      tasks.length === 0 && h('div', { class: 'empty' },
        icon(list ? 'list' : viewIcons[view]),
        h('p', {}, t(view === 'myday' ? 'empty.myday' : 'empty')),
        view === 'myday' && h('p', { class: 'secondary' }, t('empty.mydayHint'))),
      done.length > 0 && section('completed', t('completed'), done, () => rows(done, null))));
}

