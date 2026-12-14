import { AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { axiosClient } from '../api/axiosClient';
import { predictionsApi } from '../api/predictionsApi';
import type { RankingSummaryResponse } from '../types/predictions';

const summary: RankingSummaryResponse = {
  rankings: [],
  totalPopulation: 0,
  eligibleForRanking: 0,
  excludedCount: 0,
  exclusionReasons: {
    slaUnavailable: 0,
    satisfactionUnavailable: 0,
    invalidSlaProbability: 0,
    invalidSatisfactionScore: 0,
    estimatedDurationUnavailable: 0,
  },
  unrankedTickets: [],
};

describe('predictionsApi.getRanking', () => {
  afterEach(() => vi.restoreAllMocks());

  it('sends topN=50 in the ranking query string', async () => {
    const signal = new AbortController().signal;
    const config: InternalAxiosRequestConfig = {
      headers: new AxiosHeaders(),
      method: 'get',
      url: 'Predictions/ranking?topN=50',
    };
    const response: AxiosResponse<RankingSummaryResponse> = {
      data: summary,
      status: 200,
      statusText: 'OK',
      headers: new AxiosHeaders(),
      config,
    };
    const get = vi.spyOn(axiosClient, 'get').mockResolvedValue(response);

    await expect(predictionsApi.getRanking(50, signal)).resolves.toBe(summary);

    expect(get).toHaveBeenCalledWith('Predictions/ranking?topN=50', { signal });
  });
});
