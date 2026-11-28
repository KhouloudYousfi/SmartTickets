export type MonthlyForecastMethod =
  | 'Naive'
  | 'MovingAverage3'
  | 'RecencyWeightedMovingAverage3';

export interface MonthlyForecastPoint {
  month: string;
  value: number;
  horizon: number;
  method: MonthlyForecastMethod;
}

export interface MonthlyForecast {
  isAvailable: boolean;
  unavailableReason: string | null;
  lastObservedMonth: string | null;
  points: MonthlyForecastPoint[];
}

export interface SatisfactionPartialMonthObservation {
  month: string;
  isAvailable: boolean;
  unavailableReason: string | null;
  average: number | null;
  count: number;
  asOfUtc: string;
}
