// Application state. Changes show immediately, are sent to the API, and are reloaded from it if that fails.
import { api } from './api.js';
import { today } from './dates.js';
import { isInMyDay } from './model.js';
import { toast } from './dom.js';

export const state = {
  user: null, groups: [], lists: [], tasks: [], categories: [], myDay: [],
  view: 'myday', selectedTaskId: null, sidebarOpen: false, suggestionsOpen: false, uploading: new Set(),
};

let listener = () => {};
let renderQueued = false;

export const onChange = (callback) => {
  listener = callback;
};

export function changed() {
  if (renderQueued) return;
  renderQueued = true;
  queueMicrotask(() => {
    renderQueued = false;
    listener();
  });
}

// Preferences of this browser.
export const preference = (key, fallback) => {
  try {
    return JSON.parse(localStorage.getItem(`todo.${key}`)) ?? fallback;
  } catch {
    return fallback;
  }
};

export function setPreference(key, value) {
  localStorage.setItem(`todo.${key}`, JSON.stringify(value));
  changed();
}

export const findTask = (taskId) => state.tasks.find((task) => task.id === taskId);
export const findList = (listId) => state.lists.find((list) => list.id === listId);
export const defaultList = () => state.lists.find((list) => list.isDefault);

let changesInFlight = 0;
let changeCount = 0;
let refreshPostponed = false;

/** Reloads everything. Postponed while local changes are being sent, since the answer could predate them. */
export async function refresh() {
  if (changesInFlight > 0) {
    refreshPostponed = true;
    return;
  }

  const before = changeCount;
  const workspace = await api.getWorkspace();
  if (before !== changeCount) {
    await refresh();
    return;
  }

  Object.assign(state, workspace);
  if (state.selectedTaskId && !findTask(state.selectedTaskId)) state.selectedTaskId = null;
  changed();
}

async function track(work) {
  changesInFlight++;
  changeCount++;
  try {
    return await work();
  } finally {
    changesInFlight--;
    if (changesInFlight === 0 && refreshPostponed) {
      refreshPostponed = false;
      refresh().catch(() => {});
    }
  }
}

/** Runs a change that was already applied locally; on failure, tells the user and restores the server state. */
async function commit(work) {
  try {
    return await track(work);
  } catch (error) {
    toast(error.message, 'error');
    refresh().catch(() => {});
    return null;
  }
}

/** Runs a change whose result is needed first. Errors are left to the caller, usually a dialog. */
async function perform(work) {
  const result = await track(work);
  await refresh();
  return result;
}

// Changes to one task are sent one at a time, in order.
const taskQueues = new Map();

function enqueue(taskId, work) {
  const previous = taskQueues.get(taskId);
  const next = commit(async () => {
    await previous?.last;
    return work();
  });
  const entry = { last: next };
  taskQueues.set(taskId, entry);
  next.then((saved) => {
    // Older answers must not overwrite changes that are still waiting.
    if (taskQueues.get(taskId) !== entry) return;
    taskQueues.delete(taskId);
    const task = findTask(taskId);
    if (saved && task) {
      Object.assign(task, saved);
      changed();
    }
  });
  return next;
}

export async function createTask(fields, addToMyDay) {
  const task = await commit(() => api.createTask(fields));
  if (!task) return null;
  if (!findTask(task.id)) state.tasks.push(task);
  if (addToMyDay) setMyDay(task, true);
  changed();
  return task;
}

export function updateTask(task, fields) {
  const { listId } = task;
  Object.assign(task, fields);
  if ('completed' in fields) task.completedAt = fields.completed ? new Date().toISOString() : null;
  changed();
  return enqueue(task.id, () => api.updateTask(listId, task.id, fields));
}

export function moveTask(task, targetId) {
  const { listId } = task;
  if (targetId === listId) return;
  task.listId = targetId;
  if (task.assigneeId && !findList(targetId).members.some((member) => member.userId === task.assigneeId)) task.assigneeId = null;
  changed();
  enqueue(task.id, () => api.moveTask(listId, task.id, targetId));
}

export function deleteTask(task) {
  const { listId } = task;
  state.tasks = state.tasks.filter((other) => other.id !== task.id);
  if (state.selectedTaskId === task.id) state.selectedTaskId = null;
  changed();
  enqueue(task.id, () => api.deleteTask(listId, task.id));
}

export function setMyDay(task, included) {
  const { listId } = task;
  const date = today();
  if (included === isInMyDay(state, task, date)) return;
  state.myDay = state.myDay.filter((entry) => entry.taskId !== task.id);
  if (included) state.myDay.push({ taskId: task.id, date });
  changed();
  enqueue(task.id, async () => {
    await (included ? api.addToMyDay(task.id, { listId, date }) : api.removeFromMyDay(task.id));
    return null;
  });
}

export async function attachFiles(task, files) {
  state.uploading.add(task.id);
  changed();
  for (const file of files) {
    // The task may have been moved, or reloaded, during the previous upload.
    const { listId } = findTask(task.id) ?? task;
    await enqueue(task.id, () => api.attach(listId, task.id, file));
  }
  state.uploading.delete(task.id);
  changed();
}

export function detachFile(task, fileId) {
  const { listId } = task;
  task.attachments = task.attachments.filter((file) => file.id !== fileId);
  changed();
  enqueue(task.id, () => api.detach(listId, task.id, fileId));
}

let arranging = Promise.resolve();

/** Saves a new order of the groups and lists. */
export function arrange({ groups = state.groups, lists = state.lists }) {
  state.groups = groups;
  state.lists = lists;
  changed();
  const groupIds = groups.map((group) => group.id);
  const placements = lists.filter((list) => !list.isDefault).map((list) => ({ listId: list.id, groupId: list.groupId ?? null }));
  const previous = arranging;
  arranging = commit(async () => {
    await previous;
    return api.arrange(groupIds, placements);
  });
}

export const createGroup = (name) => perform(() => api.createGroup({ name }));
export const renameGroup = (groupId, name) => perform(() => api.renameGroup(groupId, { name }));
export const deleteGroup = (groupId) => perform(() => api.deleteGroup(groupId));
export const createList = (fields) => perform(() => api.createList(fields));
export const updateList = (listId, fields) => perform(() => api.updateList(listId, fields));
export const deleteList = (listId) => perform(() => api.deleteList(listId));
export const createInvite = (listId) => perform(() => api.createInvite(listId));
export const revokeInvite = (listId) => perform(() => api.revokeInvite(listId));
export const removeMember = (listId, userId) => perform(() => api.removeMember(listId, userId));
export const joinList = (invite) => perform(() => api.join(invite));
export const createCategory = (fields) => perform(() => api.createCategory(fields));
export const updateCategory = (categoryId, fields) => perform(() => api.updateCategory(categoryId, fields));
export const deleteCategory = (categoryId) => perform(() => api.deleteCategory(categoryId));
