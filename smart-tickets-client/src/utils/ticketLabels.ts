const priorityLabels: Record<string, string> = {
  Low: 'Faible',
  Medium: 'Moyenne',
  High: 'Haute',
  Critical: 'Critique',
};

export function formatPriorityLabel(value: string | null | undefined): string {
  if (!value) return 'Non définie';
  return priorityLabels[value] ?? value;
}
