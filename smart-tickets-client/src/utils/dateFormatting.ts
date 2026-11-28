export const BUSINESS_TIME_ZONE = 'Africa/Tunis';

type DateValue = string | number | Date;

function parseDate(value: DateValue): Date | null {
  if (typeof value === 'string') {
    const dateOnly = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
    if (dateOnly) {
      const [, year, month, day] = dateOnly.map(Number);
      const parsed = new Date(Date.UTC(year, month - 1, day, 12));
      if (
        parsed.getUTCFullYear() !== year
        || parsed.getUTCMonth() !== month - 1
        || parsed.getUTCDate() !== day
      ) return null;
      return parsed;
    }
  }

  const parsed = new Date(value);
  return Number.isFinite(parsed.getTime()) ? parsed : null;
}

export function formatDateInTimeZone(
  value: DateValue,
  timeZone = BUSINESS_TIME_ZONE,
): string {
  const date = parseDate(value);
  if (!date) return '—';

  return new Intl.DateTimeFormat('fr-FR', {
    timeZone,
    day: '2-digit',
    month: 'long',
    year: 'numeric',
  }).format(date);
}

export function formatDateTimeInTimeZone(
  value: DateValue,
  timeZone = BUSINESS_TIME_ZONE,
): string {
  const date = parseDate(value);
  if (!date) return '—';

  return new Intl.DateTimeFormat('fr-FR', {
    timeZone,
    day: '2-digit',
    month: 'long',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(date);
}
