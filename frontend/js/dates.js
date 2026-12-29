// Due dates are calendar days ("2026-12-29"), independent of any time zone.

export function toIso(date) {
  const pad = (n) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

export const today = () => toIso(new Date());

export function parseIso(iso) {
  const [year, month, day] = iso.split('-').map(Number);
  return new Date(year, month - 1, day);
}

export function addDays(iso, days) {
  const date = parseIso(iso);
  date.setDate(date.getDate() + days);
  return toIso(date);
}

export function dueBucket(iso, now) {
  if (!iso) return 'none';
  if (iso < now) return 'overdue';
  if (iso === now) return 'today';
  return iso === addDays(now, 1) ? 'tomorrow' : 'later';
}
