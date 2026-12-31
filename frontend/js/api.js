import { authorizationHeader } from './auth.js';
import { has, t } from './i18n.js';
import { trackError } from './telemetry.js';

let baseUrl = '/api';

export function initApi(url) {
  baseUrl = url;
}

export class ApiError extends Error {
  constructor(code, message) {
    super(has(`error.${code}`) ? t(`error.${code}`) : message);
    this.code = code;
  }
}

async function send(method, path, { json, body, type } = {}) {
  let response;
  try {
    const headers = { Authorization: await authorizationHeader() };
    if (json !== undefined) headers['Content-Type'] = 'application/json';
    else if (type) headers['Content-Type'] = type;
    response = await fetch(`${baseUrl}/${path}`, { method, headers, body: json === undefined ? body : JSON.stringify(json) });
  } catch (error) {
    console.error(error);
    trackError(error);
    throw new ApiError('offline', error.message);
  }

  if (response.ok) return response;
  const problem = await response.json().catch(() => ({}));
  throw new ApiError(problem.code ?? 'internal_error', problem.message);
}

const call = async (...args) => {
  const response = await send(...args);
  return response.status === 204 ? null : response.json();
};

const id = encodeURIComponent;
const taskPath = (listId, taskId) => `lists/${id(listId)}/tasks/${id(taskId)}`;

export const api = {
  getWorkspace: () => call('GET', 'workspace'),
  arrange: (groups, lists) => call('PUT', 'sidebar', { json: { groups, lists } }),
  createGroup: (json) => call('POST', 'groups', { json }),
  renameGroup: (groupId, json) => call('PUT', `groups/${id(groupId)}`, { json }),
  deleteGroup: (groupId) => call('DELETE', `groups/${id(groupId)}`),
  createCategory: (json) => call('POST', 'categories', { json }),
  updateCategory: (categoryId, json) => call('PUT', `categories/${id(categoryId)}`, { json }),
  deleteCategory: (categoryId) => call('DELETE', `categories/${id(categoryId)}`),
  addToMyDay: (taskId, json) => call('PUT', `myday/${id(taskId)}`, { json }),
  removeFromMyDay: (taskId) => call('DELETE', `myday/${id(taskId)}`),
  createList: (json) => call('POST', 'lists', { json }),
  updateList: (listId, json) => call('PUT', `lists/${id(listId)}`, { json }),
  deleteList: (listId) => call('DELETE', `lists/${id(listId)}`),
  createInvite: (listId) => call('POST', `lists/${id(listId)}/invite`),
  revokeInvite: (listId) => call('DELETE', `lists/${id(listId)}/invite`),
  removeMember: (listId, userId) => call('DELETE', `lists/${id(listId)}/members/${id(userId)}`),
  previewInvite: (json) => call('POST', 'join/preview', { json }),
  join: (json) => call('POST', 'join', { json }),
  createTask: (json) => call('POST', 'tasks', { json }),
  updateTask: (listId, taskId, json) => call('PATCH', taskPath(listId, taskId), { json }),
  deleteTask: (listId, taskId) => call('DELETE', taskPath(listId, taskId)),
  moveTask: (listId, taskId, target) => call('POST', `${taskPath(listId, taskId)}/move`, { json: { listId: target } }),
  attach: (listId, taskId, file) => call('POST', `${taskPath(listId, taskId)}/attachments?name=${id(file.name)}`, { body: file, type: file.type || 'application/octet-stream' }),
  detach: (listId, taskId, fileId) => call('DELETE', `${taskPath(listId, taskId)}/attachments/${id(fileId)}`),
  download: async (listId, taskId, fileId) => (await send('GET', `${taskPath(listId, taskId)}/attachments/${id(fileId)}`)).blob(),
};
