import { signOut } from './auth.js';
import { api } from './api.js';
import { confirmDialog, field, h, icon, iconButton, openDialog, select, toast } from './dom.js';
import { language, languages, setLanguage, t } from './i18n.js';
import {
  changed, createCategory, createGroup, createInvite, createList, deleteCategory, deleteGroup, deleteList, findList,
  joinList, preference, removeMember, renameGroup, revokeInvite, setPreference, state, updateCategory, updateList,
} from './store.js';

const emojis = ['📋', '🛒', '🏠', '💼', '🎯', '📚', '🎮', '💸', '✈️', '🗺️', '💻', '🎁', '🍽️', '🏥', '🐾', '🌱'];
export const colors = ['red', 'orange', 'yellow', 'green', 'teal', 'blue', 'purple', 'pink', 'brown', 'gray'];
export const taskTypes = () => ['action', 'deadline', 'shopping'].map((type) => [type, t(`type.${type}`)]);

const nameField = (value = '', maxlength = 100) =>
  field(t('name'), h('input', { name: 'name', required: true, maxlength, autofocus: true, autocomplete: 'off', value }));

const radios = (name, legend, className, options, selected) => h('fieldset', { class: className },
  h('legend', { class: 'field-label' }, legend),
  options.map(([value, label, content]) => h('label', { title: label },
    h('input', { type: 'radio', name, value, checked: value === selected, 'aria-label': label }), content)));

export function openListDialog(list = null, groupId = null) {
  const icons = list?.icon && !emojis.includes(list.icon) ? [list.icon, ...emojis] : emojis;
  openDialog({
    title: t(list ? 'editList' : 'newList'),
    body: [
      nameField(list?.name),
      radios('icon', t('listIcon'), 'emoji-picker', [['', t('noIcon'), icon('list')], ...icons.map((emoji) => [emoji, emoji, emoji])], list?.icon ?? ''),
      !list && state.groups.length > 0 && field(t('group'), select({ name: 'groupId', value: groupId ?? '' }, [['', t('noGroup')], ...state.groups.map((group) => [group.id, group.name])])),
      field(t('defaultType'), select({ name: 'defaultTaskType', value: list?.defaultTaskType ?? 'action' }, taskTypes())),
    ],
    submit: {
      label: t(list ? 'save' : 'create'),
      run: async (form) => {
        const fields = { name: form.get('name'), icon: form.get('icon') || null, defaultTaskType: form.get('defaultTaskType') };
        if (list) {
          await updateList(list.id, fields);
        } else {
          const created = await createList({ ...fields, groupId: form.get('groupId') || null });
          location.hash = `#/view/${created.id}`;
        }
      },
    },
  });
}

export function openGroupDialog(group = null) {
  openDialog({
    title: t(group ? 'renameGroup' : 'newGroup'),
    body: [nameField(group?.name)],
    submit: {
      label: t(group ? 'save' : 'create'),
      run: (form) => (group ? renameGroup(group.id, form.get('name')) : createGroup(form.get('name'))),
    },
  });
}

export const confirmDeleteGroup = (group) => confirmDialog(group.name, t('deleteGroup'), () => deleteGroup(group.id));

export const confirmLeaveOrDelete = (list) => (list.isOwner
  ? confirmDialog(t('confirmDeleteList', { name: list.name }), t('deleteList'), () => deleteList(list.id))
  : confirmDialog(t('confirmLeaveList', { name: list.name }), t('leaveList'), () => removeMember(list.id, state.user.id)));

/** Shows the members of a list and, to its owner, the invitation link. */
export function openShareDialog(listId) {
  const content = h('div', { class: 'share' });
  const attempt = (work) => async (event) => {
    const button = event.currentTarget;
    button.disabled = true;
    try {
      await work();
      draw(findList(listId));
    } catch (error) {
      toast(error.message, 'error');
      button.disabled = false;
    }
  };

  let link = null;
  const loadLink = async () => {
    const { token } = await createInvite(listId);
    link = `${location.origin}/#/join/${listId}/${token}`;
  };

  function draw(list) {
    if (!list) {
      dialog?.close();
      return;
    }

    const owner = list.isOwner && [
      h('p', {}, t('shareIntro')),
      link
        ? h('div', { class: 'share-link' },
          h('input', { readonly: true, value: link, 'aria-label': t('share'), onfocus: (event) => event.target.select() }),
          h('button', {
            type: 'button',
            class: 'primary',
            onclick: async () => {
              await navigator.clipboard.writeText(link);
              toast(t('linkCopied'));
            },
          }, icon('copy'), t('copyLink')))
        : h('button', { type: 'button', class: 'primary', onclick: attempt(loadLink) }, icon('share'), t('createInvite')),
      link && h('button', {
        type: 'button',
        onclick: attempt(async () => {
          await revokeInvite(listId);
          link = null;
        }),
      }, t('stopSharing')),
    ];

    content.replaceChildren(...[owner, h('h3', {}, t('members')), h('ul', { class: 'members' }, list.members.map((member) => h('li', {},
      h('div', {},
        h('div', {}, member.name, member.userId === state.user.id && ` (${t('you')})`),
        h('div', { class: 'secondary' }, member.email)),
      member.userId === list.members[0].userId
        ? h('span', { class: 'secondary' }, t('owner'))
        : list.isOwner && h('button', {
          type: 'button',
          onclick: () => confirmDialog(t('confirmRemoveMember', { name: member.name }), t('remove'), async () => {
            await removeMember(listId, member.userId);
            link = null;
            draw(findList(listId));
          }),
        }, t('remove')))))].flat().filter(Boolean));
  }

  const list = findList(listId);
  draw(list);
  const dialog = openDialog({ title: `${t('share')} — ${list.name}`, body: [content] });
  // The link already exists: show it right away.
  if (list.hasInvite) loadLink().then(() => draw(findList(listId))).catch((error) => toast(error.message, 'error'));
}

/** Asks for confirmation before joining a list from an invitation link. */
export async function openJoinDialog(invite) {
  try {
    const preview = await api.previewInvite(invite);
    if (preview.alreadyMember) {
      await joinList(invite);
      location.hash = `#/view/${preview.listId}`;
      return;
    }

    openDialog({
      title: t('joinTitle', { name: preview.name }),
      body: [h('p', {}, t('joinText', { owner: preview.ownerName }))],
      submit: {
        label: t('join'),
        run: async () => {
          await joinList(invite);
          location.hash = `#/view/${preview.listId}`;
        },
      },
    });
  } catch (error) {
    toast(error.message, 'error');
  }
}

export function openCategoryDialog(category = null, onCreated = null) {
  openDialog({
    title: t(category ? 'editCategory' : 'newCategory'),
    body: [
      nameField(category?.name, 50),
      radios('color', t('color'), 'color-picker', colors.map((color) => [color, t(`color.${color}`), h('span', { class: `swatch ${color}` })]), category?.color ?? 'blue'),
    ],
    submit: {
      label: t(category ? 'save' : 'create'),
      run: async (form) => {
        const fields = { name: form.get('name'), color: form.get('color') };
        if (category) await updateCategory(category.id, fields);
        else onCreated?.(await createCategory(fields));
      },
    },
  });
}

function openCategoriesDialog() {
  const own = state.categories.filter((category) => category.editable);
  const dialog = openDialog({
    title: t('manageCategories'),
    body: [
      h('ul', { class: 'members' }, own.map((category) => h('li', {},
        h('div', { class: 'category-name' }, h('span', { class: `swatch ${category.color}` }), category.name),
        h('div', {},
          iconButton('edit', `${t('editCategory')} ${category.name}`, { onclick: () => { dialog.close(); openCategoryDialog(category); } }),
          iconButton('delete', `${t('delete')} ${category.name}`, {
            onclick: () => {
              dialog.close();
              confirmDialog(t('confirmDeleteCategory', { name: category.name }), t('delete'), () => deleteCategory(category.id));
            },
          }))))),
      h('button', { type: 'button', onclick: () => { dialog.close(); openCategoryDialog(); } }, icon('add'), t('newCategory')),
    ],
  });
}

export function openSettings() {
  const dialog = openDialog({
    title: t('settings'),
    body: [
      field(t('theme'), select({
        value: localStorage.getItem('todo.theme') ?? 'system',
        onchange: (event) => {
          localStorage.setItem('todo.theme', event.target.value);
          dispatchEvent(new Event('themechange'));
        },
      }, ['system', 'light', 'dark'].map((theme) => [theme, t(`theme.${theme}`)]))),
      field(t('language'), select({
        value: language(),
        onchange: (event) => {
          localStorage.setItem('todo.language', event.target.value);
          setLanguage(event.target.value);
          dialog.close();
          changed();
          openSettings();
        },
      }, Object.entries(languages))),
      h('button', { type: 'button', onclick: () => { dialog.close(); openCategoriesDialog(); } }, icon('tag'), t('manageCategories')),
      h('div', { class: 'account' },
        h('span', { class: 'field-label' }, t('account')),
        h('div', {}, state.user.name),
        h('div', { class: 'secondary' }, state.user.email),
        h('button', { type: 'button', onclick: signOut }, icon('sign-out'), t('signOut'))),
    ],
  });
}

export const viewPreference = (view, name, fallback) => preference('views', {})[view]?.[name] ?? fallback;

export function setViewPreference(view, name, value) {
  const views = preference('views', {});
  setPreference('views', { ...views, [view]: { ...views[view], [name]: value } });
}
