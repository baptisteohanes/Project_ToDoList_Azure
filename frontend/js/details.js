// The right-hand panel with everything about one task.
import { api } from './api.js';
import { addDays, today } from './dates.js';
import { confirmDialog, dateInput, field, h, icon, iconButton, openMenu, select, toast } from './dom.js';
import { formatDate, formatSize, t } from './i18n.js';
import { isInMyDay } from './model.js';
import { attachFiles, changed, deleteTask, detachFile, findList, findTask, moveTask, setMyDay, state, updateTask } from './store.js';
import { openCategoryDialog, taskTypes } from './dialogs.js';
import { categoriesOf, checkButton, listName, starButton } from './view.js';

const maxFileSize = 10 * 1024 * 1024;
// SVG is left out: it can carry scripts.
const previewTypes = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];

export function closeDetails() {
  const id = state.selectedTaskId;
  state.selectedTaskId = null;
  changed();
  requestAnimationFrame(() => document.querySelector(`[data-key="open-${id}"]`)?.focus());
}

// Text is saved a moment after typing stops, and when leaving the field.
const timers = new Map();

function textProps(task, name, { required = false } = {}) {
  const key = `detail-${name}-${task.id}`;
  const save = (value) => {
    clearTimeout(timers.get(key));
    timers.delete(key);
    const text = value.trim();
    const current = findTask(task.id);
    if (!current || text === (current[name] ?? '') || (required && !text)) return;
    updateTask(current, { [name]: text || null });
  };
  return {
    dataset: { key },
    value: task[name] ?? '',
    oninput: (event) => {
      const { value } = event.target;
      clearTimeout(timers.get(key));
      timers.set(key, setTimeout(() => save(value), 1000));
    },
    onblur: (event) => save(event.target.value),
  };
}

function categoryPicker(task) {
  const toggle = (id) => updateTask(task, {
    categoryIds: task.categoryIds.includes(id) ? task.categoryIds.filter((other) => other !== id) : [...task.categoryIds, id],
  });
  const openPicker = (event) => openMenu(event.currentTarget, [
    ...state.categories.filter((category) => category.editable).map((category) => ({
      label: category.name, swatch: category.color, checked: task.categoryIds.includes(category.id), run: () => toggle(category.id),
    })),
    { label: t('newCategory'), icon: 'add', run: () => openCategoryDialog(null, (category) => toggle(category.id)) },
  ]);
  return h('div', { class: 'detail-block' },
    h('span', { class: 'field-label' }, t('categories')),
    h('div', { class: 'chips' },
      categoriesOf(task).map((category) => h('span', { class: `chip ${category.color}` }, category.name,
        iconButton('close', t('removeCategory', { name: category.name }), { onclick: () => toggle(category.id) }))),
      h('button', { type: 'button', class: 'subtle', dataset: { key: 'add-category' }, onclick: openPicker }, icon('tag'), t('addCategory'))));
}

// Object URLs of image previews, by attachment id.
const previews = new Map();

function preview(task, file) {
  if (!previewTypes.includes(file.contentType)) return icon('document', 'file-icon');
  if (!previews.has(file.id)) {
    previews.set(file.id, null);
    api.download(task.listId, task.id, file.id).then((blob) => {
      previews.set(file.id, URL.createObjectURL(blob));
      changed();
    }).catch(() => previews.delete(file.id));
  }
  const url = previews.get(file.id);
  return url ? h('img', { src: url, alt: '' }) : icon('document', 'file-icon');
}

async function download(task, file) {
  try {
    const url = URL.createObjectURL(await api.download(task.listId, task.id, file.id));
    h('a', { href: url, download: file.name }).click();
    setTimeout(() => URL.revokeObjectURL(url), 60_000);
  } catch (error) {
    toast(error.message, 'error');
  }
}

function filePicker(task) {
  const upload = (files) => {
    const accepted = files.filter((file) => file.size <= maxFileSize);
    if (accepted.length < files.length) toast(t('error.file_too_large'), 'error');
    if (accepted.length > 0) attachFiles(task, accepted);
  };
  const input = h('input', { type: 'file', multiple: true, hidden: true, onchange: (event) => upload([...event.target.files]) });
  const uploading = state.uploading.has(task.id);
  return h('div', {
    class: 'detail-block',
    ondragover: (event) => { if (event.dataTransfer.types.includes('Files')) event.preventDefault(); },
    ondrop: (event) => {
      if (event.dataTransfer.files.length === 0) return;
      event.preventDefault();
      upload([...event.dataTransfer.files]);
    },
  },
  h('span', { class: 'field-label' }, t('files')),
  task.attachments.length > 0 && h('ul', { class: 'files' }, task.attachments.map((file) => h('li', {},
    h('button', { type: 'button', class: 'file', title: t('openFile', { name: file.name }), onclick: () => download(task, file) },
      preview(task, file),
      h('span', {}, h('span', { class: 'file-name' }, file.name), h('span', { class: 'secondary' }, formatSize(file.size)))),
    iconButton('close', t('removeFile', { name: file.name }), { onclick: () => detachFile(task, file.id) })))),
  input,
  h('button', { type: 'button', class: 'subtle', disabled: uploading, dataset: { key: 'add-file' }, onclick: () => input.click() },
    icon('attach'), t(uploading ? 'uploading' : 'addFile')));
}

function setType(task, taskType) {
  // A deadline needs a date: start with today, which is then easy to change.
  updateTask(task, taskType === 'deadline' && !task.dueDate ? { taskType, dueDate: today() } : { taskType });
}

function setDueDate(task, dueDate) {
  if (dueDate) updateTask(task, { dueDate });
  else updateTask(task, task.taskType === 'deadline' ? { dueDate: null, taskType: 'action' } : { dueDate: null });
}

export function renderDetails() {
  const task = findTask(state.selectedTaskId);
  if (!task) return null;
  const list = findList(task.listId);
  const inMyDay = isInMyDay(state, task, today());

  return h('aside', { class: 'details', 'aria-label': t('details'), onkeydown: (event) => { if (event.key === 'Escape') closeDetails(); } },
    h('div', { class: 'details-scroll', dataset: { scroll: `details-${task.id}` } },
      h('div', { class: 'details-title' },
        checkButton(task, 'detail'),
        h('textarea', { rows: 1, maxlength: 500, 'aria-label': t('title'), ...textProps(task, 'title', { required: true }), onkeydown: (event) => {
          if (event.key !== 'Enter') return;
          event.preventDefault();
          event.target.blur();
        } }),
        starButton(task, 'detail')),
      h('button', { type: 'button', class: `my-day ${inMyDay ? 'on' : ''}`, 'aria-pressed': String(inMyDay), dataset: { key: 'detail-myday' }, onclick: () => setMyDay(task, !inMyDay) },
        icon('sun'), h('span', {}, t(inMyDay ? 'inMyDay' : 'addToMyDay')), inMyDay && icon('close')),
      field(t('list'), select({ value: task.listId, dataset: { key: 'detail-list' }, onchange: (event) => moveTask(task, event.target.value) }, state.lists.map((other) => [other.id, listName(other)]))),
      field(t('type'), select({ value: task.taskType, dataset: { key: 'detail-type' }, onchange: (event) => setType(task, event.target.value) }, taskTypes())),
      task.taskType === 'shopping' && field(t('quantity'), h('input', { maxlength: 50, autocomplete: 'off', ...textProps(task, 'quantity') })),
      h('div', { class: 'detail-block' },
        field(t('dueDate'), dateInput({ value: task.dueDate ?? '', dataset: { key: `detail-due-${task.id}` } }, (value) => setDueDate(task, value || null))),
        h('div', { class: 'chips' },
          [['due.today', 0], ['due.tomorrow', 1]].map(([label, days]) => h('button', { type: 'button', class: 'subtle', onclick: () => setDueDate(task, addDays(today(), days)) }, t(label))),
          task.dueDate && h('button', { type: 'button', class: 'subtle', onclick: () => setDueDate(task, null) }, t('clearDate')))),
      list.members.length > 1 && field(t('assignee'), select({ value: task.assigneeId ?? '', dataset: { key: 'detail-assignee' }, onchange: (event) => updateTask(task, { assigneeId: event.target.value || null }) },
        [['', t('nobody')], ...list.members.map((member) => [member.userId, member.name])])),
      categoryPicker(task),
      filePicker(task),
      field(t('note'), h('textarea', { rows: 6, maxlength: 20000, placeholder: t('addNote'), ...textProps(task, 'note') }))),
    h('footer', {},
      iconButton('chevron-right', t('close'), { onclick: closeDetails }),
      h('span', { class: 'secondary' }, t('created', { date: formatDate(new Date(task.createdAt), { day: 'numeric', month: 'long', year: 'numeric' }) })),
      iconButton('delete', t('deleteTask'), { onclick: () => confirmDialog(t('confirmDeleteTask', { name: task.title }), t('deleteTask'), () => deleteTask(findTask(task.id) ?? task)) })));
}
