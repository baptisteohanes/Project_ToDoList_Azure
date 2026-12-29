const en = {
  appName: 'To Do',
  'view.myday': 'My Day', 'view.important': 'Important', 'view.planned': 'Planned', 'view.all': 'All',
  'view.completed': 'Completed', 'view.assigned': 'Assigned to me', 'view.tasks': 'Tasks',
  signIn: 'Sign in with Microsoft', signInHint: 'Use your personal, work or school Microsoft account.',
  signInDev: 'Local development: pick any name', signOut: 'Sign out',
  notConfigured: 'Sign-in is not configured yet. Set ENTRA_CLIENT_ID and deploy again (see the README).',
  loading: 'Loading…', retry: 'Try again',
  menu: 'Navigation', settings: 'Settings', options: 'Options for {name}', close: 'Close', cancel: 'Cancel', save: 'Save',
  delete: 'Delete', create: 'Create', back: 'Back',
  newList: 'New list', newGroup: 'New group', editList: 'Edit list', renameGroup: 'Rename group', name: 'Name',
  listIcon: 'Icon', noIcon: 'None', group: 'Group', noGroup: 'No group', defaultType: 'New tasks are',
  moveUp: 'Move up', moveDown: 'Move down', moveToGroup: 'Move to group', deleteGroup: 'Delete group (keeps its lists)',
  deleteList: 'Delete list', leaveList: 'Leave list', share: 'Share list', shared: 'Shared',
  confirmDeleteList: 'Delete “{name}”, its tasks and its files? This affects everyone it is shared with.',
  confirmLeaveList: 'Leave “{name}”? You will need a new invitation to come back.',
  confirmDeleteTask: 'Delete “{name}”? This cannot be undone.',
  confirmDeleteCategory: 'Delete the category “{name}”? It will be removed from all tasks.',
  confirmRemoveMember: 'Remove {name} from this list? The current invitation link will stop working.',
  shareIntro: 'Anyone with this link and a Microsoft account can join and edit the list. Members see each other’s name and email address.',
  createInvite: 'Create invitation link', copyLink: 'Copy link', linkCopied: 'Link copied', stopSharing: 'Disable the link',
  members: 'Members', owner: 'Owner', remove: 'Remove', you: 'you',
  joinTitle: 'Join “{name}”?', joinText: '{owner} invited you to this shared list. Its members will see your name and email address.', join: 'Join list',
  addTask: 'Add a task', add: 'Add', list: 'List', type: 'Type', dueDate: 'Due date', quantity: 'Quantity',
  'type.action': 'Action', 'type.deadline': 'Deadline', 'type.shopping': 'Shopping',
  layoutGrid: 'Grid', layoutList: 'List', sort: 'Sort', groupBy: 'Group', suggestions: 'Suggestions',
  'sort.manual': 'My order', 'sort.importance': 'Importance', 'sort.due': 'Due date', 'sort.alpha': 'Alphabetically', 'sort.created': 'Creation date',
  'groupBy.none': 'No grouping', 'groupBy.list': 'List', 'groupBy.category': 'Category', 'groupBy.due': 'Due date', 'groupBy.type': 'Type',
  'due.overdue': 'Overdue', 'due.today': 'Today', 'due.tomorrow': 'Tomorrow', 'due.later': 'Later', 'due.none': 'No due date',
  'suggest.due': 'Due or overdue', 'suggest.earlier': 'From previous days', 'suggest.recent': 'Recently added', noSuggestions: 'Nothing to suggest right now.',
  noCategory: 'No category', completed: 'Completed', title: 'Title', importance: 'Importance',
  complete: 'Mark “{name}” as completed', reopen: 'Mark “{name}” as not completed', star: 'Mark “{name}” as important', unstar: 'Remove importance from “{name}”',
  'empty.myday': 'Focus on your day', 'empty.mydayHint': 'Add a task here, or pick some from the suggestions.', empty: 'No tasks here yet',
  details: 'Task details', addToMyDay: 'Add to My Day', inMyDay: 'Added to My Day', assignee: 'Assigned to', nobody: 'Nobody',
  categories: 'Categories', addCategory: 'Add a category', newCategory: 'New category', editCategory: 'Edit category', manageCategories: 'Manage categories', removeCategory: 'Remove the category {name}',
  color: 'Color', files: 'Files', addFile: 'Add a file', uploading: 'Uploading…', removeFile: 'Remove the file {name}', openFile: 'Download {name}',
  note: 'Note', addNote: 'Add a note', created: 'Created {date}', deleteTask: 'Delete task', clearDate: 'Remove the due date',
  theme: 'Theme', 'theme.system': 'Same as system', 'theme.light': 'Light', 'theme.dark': 'Dark', language: 'Language', account: 'Account',
  'color.red': 'Red', 'color.orange': 'Orange', 'color.yellow': 'Yellow', 'color.green': 'Green', 'color.teal': 'Teal',
  'color.blue': 'Blue', 'color.purple': 'Purple', 'color.pink': 'Pink', 'color.brown': 'Brown', 'color.gray': 'Gray',
  'error.offline': 'Could not reach the server. Check your connection.', 'error.internal_error': 'Something went wrong. Try again.',
  'error.file_too_large': 'Files are limited to 10 MB.', 'error.duplicate_category': 'You already have a category with this name.',
  'error.invite_not_found': 'This invitation is no longer valid.', 'error.not_found': 'This item no longer exists, or is no longer shared with you.',
  'error.conflict': 'Someone else changed this item. Try again.', 'error.busy': 'The service is busy. Try again in a moment.',
  'error.auth_not_configured': 'Sign-in is not configured on the server.',
};

const fr = {
  appName: 'To Do',
  'view.myday': 'Ma journée', 'view.important': 'Important', 'view.planned': 'Planifié', 'view.all': 'Toutes',
  'view.completed': 'Effectuées', 'view.assigned': 'Affectées à moi', 'view.tasks': 'Tâches',
  signIn: 'Se connecter avec Microsoft', signInHint: 'Utilisez votre compte Microsoft personnel, professionnel ou scolaire.',
  signInDev: 'Développement local : choisissez un nom', signOut: 'Se déconnecter',
  notConfigured: 'La connexion n’est pas encore configurée. Définissez ENTRA_CLIENT_ID puis redéployez (voir le README).',
  loading: 'Chargement…', retry: 'Réessayer',
  menu: 'Navigation', settings: 'Paramètres', options: 'Options de {name}', close: 'Fermer', cancel: 'Annuler', save: 'Enregistrer',
  delete: 'Supprimer', create: 'Créer', back: 'Retour',
  newList: 'Nouvelle liste', newGroup: 'Nouveau groupe', editList: 'Modifier la liste', renameGroup: 'Renommer le groupe', name: 'Nom',
  listIcon: 'Icône', noIcon: 'Aucune', group: 'Groupe', noGroup: 'Aucun groupe', defaultType: 'Les nouvelles tâches sont de type',
  moveUp: 'Monter', moveDown: 'Descendre', moveToGroup: 'Déplacer vers un groupe', deleteGroup: 'Supprimer le groupe (garde ses listes)',
  deleteList: 'Supprimer la liste', leaveList: 'Quitter la liste', share: 'Partager la liste', shared: 'Partagée',
  confirmDeleteList: 'Supprimer « {name} », ses tâches et ses fichiers ? Toutes les personnes avec qui elle est partagée la perdront.',
  confirmLeaveList: 'Quitter « {name} » ? Il vous faudra une nouvelle invitation pour revenir.',
  confirmDeleteTask: 'Supprimer « {name} » ? Cette action est irréversible.',
  confirmDeleteCategory: 'Supprimer la catégorie « {name} » ? Elle sera retirée de toutes les tâches.',
  confirmRemoveMember: 'Retirer {name} de cette liste ? Le lien d’invitation actuel ne fonctionnera plus.',
  shareIntro: 'Toute personne disposant de ce lien et d’un compte Microsoft peut rejoindre et modifier la liste. Les membres voient le nom et l’adresse e-mail des autres.',
  createInvite: 'Créer un lien d’invitation', copyLink: 'Copier le lien', linkCopied: 'Lien copié', stopSharing: 'Désactiver le lien',
  members: 'Membres', owner: 'Propriétaire', remove: 'Retirer', you: 'vous',
  joinTitle: 'Rejoindre « {name} » ?', joinText: '{owner} vous invite dans cette liste partagée. Ses membres verront votre nom et votre adresse e-mail.', join: 'Rejoindre la liste',
  addTask: 'Ajouter une tâche', add: 'Ajouter', list: 'Liste', type: 'Type', dueDate: 'Échéance', quantity: 'Quantité',
  'type.action': 'Action', 'type.deadline': 'Échéance', 'type.shopping': 'Achat',
  layoutGrid: 'Grille', layoutList: 'Liste', sort: 'Trier', groupBy: 'Grouper', suggestions: 'Suggestions',
  'sort.manual': 'Mon ordre', 'sort.importance': 'Importance', 'sort.due': 'Échéance', 'sort.alpha': 'Ordre alphabétique', 'sort.created': 'Date de création',
  'groupBy.none': 'Sans regroupement', 'groupBy.list': 'Liste', 'groupBy.category': 'Catégorie', 'groupBy.due': 'Échéance', 'groupBy.type': 'Type',
  'due.overdue': 'En retard', 'due.today': 'Aujourd’hui', 'due.tomorrow': 'Demain', 'due.later': 'Plus tard', 'due.none': 'Sans échéance',
  'suggest.due': 'À échéance ou en retard', 'suggest.earlier': 'Des jours précédents', 'suggest.recent': 'Ajoutées récemment', noSuggestions: 'Rien à suggérer pour le moment.',
  noCategory: 'Sans catégorie', completed: 'Effectuées', title: 'Titre', importance: 'Importance',
  complete: 'Marquer « {name} » comme effectuée', reopen: 'Marquer « {name} » comme non effectuée', star: 'Marquer « {name} » comme importante', unstar: 'Retirer l’importance de « {name} »',
  'empty.myday': 'Concentrez-vous sur votre journée', 'empty.mydayHint': 'Ajoutez une tâche ici, ou choisissez parmi les suggestions.', empty: 'Aucune tâche ici pour l’instant',
  details: 'Détails de la tâche', addToMyDay: 'Ajouter à Ma journée', inMyDay: 'Ajoutée à Ma journée', assignee: 'Affectée à', nobody: 'Personne',
  categories: 'Catégories', addCategory: 'Ajouter une catégorie', newCategory: 'Nouvelle catégorie', editCategory: 'Modifier la catégorie', manageCategories: 'Gérer les catégories', removeCategory: 'Retirer la catégorie {name}',
  color: 'Couleur', files: 'Fichiers', addFile: 'Ajouter un fichier', uploading: 'Envoi…', removeFile: 'Supprimer le fichier {name}', openFile: 'Télécharger {name}',
  note: 'Note', addNote: 'Ajouter une note', created: 'Créée le {date}', deleteTask: 'Supprimer la tâche', clearDate: 'Retirer l’échéance',
  theme: 'Thème', 'theme.system': 'Identique au système', 'theme.light': 'Clair', 'theme.dark': 'Sombre', language: 'Langue', account: 'Compte',
  'color.red': 'Rouge', 'color.orange': 'Orange', 'color.yellow': 'Jaune', 'color.green': 'Vert', 'color.teal': 'Turquoise',
  'color.blue': 'Bleu', 'color.purple': 'Violet', 'color.pink': 'Rose', 'color.brown': 'Marron', 'color.gray': 'Gris',
  'error.offline': 'Serveur injoignable. Vérifiez votre connexion.', 'error.internal_error': 'Une erreur est survenue. Réessayez.',
  'error.file_too_large': 'Les fichiers sont limités à 10 Mo.', 'error.duplicate_category': 'Vous avez déjà une catégorie portant ce nom.',
  'error.invite_not_found': 'Cette invitation n’est plus valide.', 'error.not_found': 'Cet élément n’existe plus, ou n’est plus partagé avec vous.',
  'error.conflict': 'Quelqu’un d’autre a modifié cet élément. Réessayez.', 'error.busy': 'Le service est occupé. Réessayez dans un instant.',
  'error.auth_not_configured': 'La connexion n’est pas configurée sur le serveur.',
};

export const languages = { en: 'English', fr: 'Français' };
const messages = { en, fr };
let current = 'en';

export function initLanguage() {
  setLanguage(localStorage.getItem('todo.language') ?? navigator.languages.map((tag) => tag.slice(0, 2)).find((tag) => tag in messages) ?? 'en');
}

export function setLanguage(language) {
  current = language in messages ? language : 'en';
  document.documentElement.lang = current;
}

export const language = () => current;

export const has = (key) => key in en;

export const t = (key, values = {}) => (messages[current][key] ?? en[key] ?? key).replace(/\{(\w+)\}/g, (_, name) => values[name] ?? '');

/** Regional variant from the browser when it matches the chosen language, such as en-GB for English. */
const locale = () => navigator.languages.find((tag) => tag.slice(0, 2) === current) ?? current;

export const formatDate = (date, options) => new Intl.DateTimeFormat(locale(), options).format(date);

export const formatSize = (bytes) => {
  const kilo = bytes / 1024;
  const [value, unit] = kilo < 1024 ? [Math.max(1, kilo), 'kilobyte'] : [kilo / 1024, 'megabyte'];
  return new Intl.NumberFormat(locale(), { style: 'unit', unit, unitDisplay: 'short', maximumFractionDigits: value < 10 ? 1 : 0 }).format(value);
};
