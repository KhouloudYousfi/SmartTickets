interface ApiError {
  message?: string;
  response?: {
    status?: number;
    data?: {
      error?: string;
      detail?: string;
      message?: string;
      title?: string;
    };
  };
}

export function apiErrorMessage(error: unknown, fallback: string): string {
  const apiError = typeof error === 'object' && error !== null
    ? error as ApiError
    : {};
  const status = apiError.response?.status;

  if (status === 401) return 'Votre session a expiré. Reconnectez-vous pour consulter ces données.';
  if (status === 403) return 'Votre compte n’est pas autorisé à consulter ces données.';
  if (status === 410) {
    return apiError.response?.data?.message
      ?? 'Cette génération n’est plus disponible. Actualisez le tableau ou rechargez le rapport.';
  }
  if (status === 503) return 'Le service de prédiction est temporairement indisponible.';
  if (status !== undefined && status >= 500) return `Le serveur a répondu HTTP ${status}.`;
  if (status === undefined && apiError.message) return `Impossible de joindre le service. ${apiError.message}`;

  return apiError.response?.data?.detail
    ?? apiError.response?.data?.message
    ?? apiError.response?.data?.title
    ?? fallback;
}
