import { describe, expect, it } from 'vitest';
import { formatDateInTimeZone, formatDateTimeInTimeZone } from '../utils/dateFormatting';

describe('date formatting', () => {
  it('formats instants in the Tunis business timezone regardless of the host timezone', () => {
    expect(formatDateTimeInTimeZone('2026-11-16T23:30:00Z')).toBe('17 novembre 2026 à 00:30');
  });

  it('keeps date-only values on their stated calendar day', () => {
    expect(formatDateInTimeZone('2026-01-01')).toBe('01 janvier 2026');
  });

  it('returns a visible placeholder for invalid dates', () => {
    expect(formatDateInTimeZone('not-a-date')).toBe('—');
  });
});
