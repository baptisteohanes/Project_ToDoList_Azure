import assert from 'node:assert/strict';
import { test } from 'node:test';
import { addDays, dueBucket } from '../frontend/js/dates.js';
import { countOpen, displayOrder, groupTasks, orderBetween, placeList, shift, sortTasks, suggestTasks, tasksInView } from '../frontend/js/model.js';

const now = '2026-12-31';
const task = (id, extra = {}) => ({
  id, listId: 'l1', title: id, order: 0, important: false, completed: false, completedAt: null, dueDate: null,
  createdAt: '2026-01-01T00:00:00Z', assigneeId: null, categoryIds: [], taskType: 'action', ...extra,
});
const stateWith = (tasks, extra = {}) => ({
  user: { id: 'me' }, tasks, myDay: [], categories: [], groups: [], lists: [{ id: 'l1' }, { id: 'l2' }], ...extra,
});
const ids = (items) => items.map((item) => item.id);

test('due buckets cross month and year boundaries', () => {
  assert.equal(addDays(now, 1), '2027-01-01');
  assert.deepEqual(['2026-12-30', now, '2027-01-01', '2027-01-02', null].map((d) => dueBucket(d, now)),
    ['overdue', 'today', 'tomorrow', 'later', 'none']);
});

test('My Day only holds what was added today', () => {
  const state = stateWith([task('a'), task('b')], { myDay: [{ taskId: 'a', date: now }, { taskId: 'b', date: '2026-12-30' }] });
  assert.deepEqual(ids(tasksInView(state, 'myday', now)), ['a']);
});

test('counts ignore completed tasks', () => {
  const state = stateWith([task('a'), task('b', { completed: true }), task('c', { listId: 'l2' })]);
  assert.equal(countOpen(state, 'l1', now), 1);
  assert.equal(countOpen(state, 'all', now), 2);
});

test('sorting by due date puts undated tasks last', () => {
  const tasks = [task('none'), task('late', { dueDate: '2027-02-01' }), task('soon', { dueDate: now })];
  assert.deepEqual(ids(sortTasks(tasks, 'due')), ['soon', 'late', 'none']);
});

test('grouping by category lists a task once and tolerates deleted categories', () => {
  const state = stateWith([task('a', { categoryIds: ['deleted', 'c1', 'c2'] }), task('b', { categoryIds: ['deleted'] })],
    { categories: [{ id: 'c2' }, { id: 'c1' }] });
  assert.deepEqual(groupTasks(state.tasks, 'category', state, now).map((s) => [s.key, ids(s.tasks)]), [['c1', ['a']], ['none', ['b']]]);
});

test('suggestions never repeat a task', () => {
  const recent = '2026-12-30T10:00:00Z';
  const state = stateWith([
    task('due', { dueDate: now, createdAt: recent }), task('earlier', { createdAt: recent }), task('new', { createdAt: recent }),
    task('old'), task('planned', { dueDate: now }), task('done', { dueDate: now, completed: true }),
  ], { myDay: [{ taskId: 'earlier', date: '2026-12-30' }, { taskId: 'planned', date: now }] });
  assert.deepEqual(suggestTasks(state, now).map((s) => [s.key, ids(s.tasks)]), [['due', ['due']], ['earlier', ['earlier']], ['recent', ['new']]]);
});

test('manual positions land between their neighbors', () => {
  const [a, b] = [task('a', { order: 20 }), task('b', { order: 10 })];
  const placed = [a, b, task('between', { order: orderBetween(a, b) }), task('top', { order: orderBetween(null, a) }), task('end', { order: orderBetween(b, null) })];
  assert.deepEqual(ids(sortTasks(placed, 'manual')), ['top', 'a', 'between', 'b', 'end']);
});

test('lists move between groups and swap only with visible neighbors', () => {
  const lists = [{ id: 'd', isDefault: true }, { id: 'x', groupId: null }, { id: 'y', groupId: 'g' }, { id: 'z', groupId: null }];
  const state = stateWith([], { groups: [{ id: 'g' }], lists });
  assert.deepEqual(ids(displayOrder(state)), ['y', 'x', 'z']);
  assert.deepEqual(ids(displayOrder({ ...state, lists: placeList(state, 'z', 'g', 'y') })), ['z', 'y', 'x']);
  const ungrouped = (list) => !list.isDefault && !list.groupId;
  assert.deepEqual(ids(shift(lists, 'x', 1, ungrouped)), ['d', 'z', 'y', 'x']);
  assert.equal(shift(lists, 'x', -1, ungrouped), null);
});
