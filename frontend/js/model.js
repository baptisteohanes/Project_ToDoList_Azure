// Pure functions deciding what each view shows, and in which order.
import { addDays, dueBucket } from './dates.js';

export const smartViews = ['myday', 'important', 'planned', 'all', 'completed', 'assigned'];

export const isInMyDay = (state, task, now) => state.myDay.some((entry) => entry.taskId === task.id && entry.date === now);

export function tasksInView(state, view, now) {
  const filters = {
    myday: (task) => isInMyDay(state, task, now),
    important: (task) => task.important,
    planned: (task) => task.dueDate !== null,
    all: () => true,
    completed: (task) => task.completed,
    assigned: (task) => task.assigneeId === state.user.id,
  };
  return state.tasks.filter(filters[view] ?? ((task) => task.listId === view));
}

export const countOpen = (state, view, now) => tasksInView(state, view, now).filter((task) => !task.completed).length;

const byOrder = (a, b) => b.order - a.order;
const comparers = {
  manual: byOrder,
  importance: (a, b) => b.important - a.important || byOrder(a, b),
  due: (a, b) => (a.dueDate ?? '9999').localeCompare(b.dueDate ?? '9999') || byOrder(a, b),
  alpha: (a, b) => a.title.localeCompare(b.title, undefined, { numeric: true, sensitivity: 'base' }),
  created: (a, b) => b.createdAt.localeCompare(a.createdAt),
  completed: (a, b) => (b.completedAt ?? '').localeCompare(a.completedAt ?? ''),
};

export const sortTasks = (tasks, sort) => [...tasks].sort(comparers[sort] ?? byOrder);

/**
 * Splits sorted tasks into sections. A task with several categories appears once, under the first one.
 * @returns {{ key: string, tasks: object[] }[]}
 */
export function groupTasks(tasks, groupBy, state, now) {
  if (groupBy === 'none') return [{ key: '', tasks }];
  const keys = {
    list: state.lists.map((list) => list.id),
    category: [...state.categories.map((category) => category.id), 'none'],
    due: ['overdue', 'today', 'tomorrow', 'later', 'none'],
    type: ['action', 'deadline', 'shopping'],
  }[groupBy];
  const known = new Set(keys);
  const keyOf = {
    list: (task) => task.listId,
    category: (task) => task.categoryIds.find((id) => known.has(id)) ?? 'none',
    due: (task) => dueBucket(task.dueDate, now),
    type: (task) => task.taskType,
  }[groupBy];
  const sections = Map.groupBy(tasks, keyOf);
  return keys.filter((key) => sections.has(key)).map((key) => ({ key, tasks: sections.get(key) }));
}

/** Open tasks worth adding to My Day, each listed once. */
export function suggestTasks(state, now, limit = 5) {
  const weekAgo = addDays(now, -7);
  const earlier = new Set(state.myDay.filter((entry) => entry.date < now).map((entry) => entry.taskId));
  const candidates = state.tasks.filter((task) => !task.completed && !isInMyDay(state, task, now));
  const taken = new Set();
  const take = (key, tasks) => {
    const picked = tasks.filter((task) => !taken.has(task.id)).slice(0, limit);
    picked.forEach((task) => taken.add(task.id));
    return { key, tasks: picked };
  };
  return [
    take('due', sortTasks(candidates.filter((task) => task.dueDate && task.dueDate <= now), 'due')),
    take('earlier', candidates.filter((task) => earlier.has(task.id))),
    take('recent', sortTasks(candidates.filter((task) => task.createdAt.slice(0, 10) >= weekAgo), 'created')),
  ].filter((section) => section.tasks.length > 0);
}

/** Position that puts a task between two others; higher positions come first. */
export function orderBetween(above, below) {
  if (above && below) return (above.order + below.order) / 2;
  if (above) return above.order - 1000;
  return below ? below.order + 1000 : 0;
}

/** Lists other than the default one, in display order: grouped lists first, then the others. */
export const displayOrder = (state) => {
  const lists = state.lists.filter((list) => !list.isDefault);
  return [...state.groups.flatMap((group) => lists.filter((list) => list.groupId === group.id)),
    ...lists.filter((list) => !list.groupId)];
};

/** Moves a list into a group (or out of any, with null), before the given list or at the end. */
export function placeList(state, listId, groupId, beforeId = null) {
  const moved = { ...state.lists.find((list) => list.id === listId), groupId };
  const lists = state.lists.filter((list) => list.id !== listId);
  const index = beforeId ? lists.findIndex((list) => list.id === beforeId) : -1;
  lists.splice(index < 0 ? lists.length : index, 0, moved);
  return lists;
}

/** Swaps an item with its neighbor among those accepted by `isPeer`. Returns null at either end. */
export function shift(items, id, direction, isPeer = () => true) {
  const peers = items.filter(isPeer);
  const other = peers[peers.findIndex((item) => item.id === id) + direction];
  if (!other) return null;
  const item = items.find((candidate) => candidate.id === id);
  return items.map((candidate) => (candidate === item ? other : candidate === other ? item : candidate));
}
