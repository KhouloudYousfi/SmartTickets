import { describe, expect, it } from 'vitest';
import { apiErrorMessage } from '../api/apiErrorMessage';

describe('apiErrorMessage', () => {
  it.each([
    [401, 'session'],
    [403, 'compte'],
    [410, 'Cette génération n’est plus disponible'],
    [500, 'serveur'],
    [503, 'prédiction'],
  ])('explains HTTP %s in user language', (status, expectedText) => {
    expect(apiErrorMessage({ response: { status } }, 'fallback')).toContain(expectedText);
  });

  it('uses the server message when a dashboard or report run has expired', () => {
    expect(apiErrorMessage(
      { response: { status: 410, data: { message: 'Rapport expiré.' } } },
      'fallback',
    )).toBe('Rapport expiré.');
  });
});
