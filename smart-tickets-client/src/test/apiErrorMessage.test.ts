import { describe, expect, it } from 'vitest';
import { apiErrorMessage } from '../api/apiErrorMessage';

describe('apiErrorMessage', () => {
  it.each([
    [401, 'session'],
    [403, 'compte'],
    [500, 'serveur'],
    [503, 'prédiction'],
  ])('explains HTTP %s in user language', (status, expectedText) => {
    expect(apiErrorMessage({ response: { status } }, 'fallback')).toContain(expectedText);
  });
});
