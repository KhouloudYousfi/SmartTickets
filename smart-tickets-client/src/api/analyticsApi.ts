import { axiosClient } from './axiosClient';
import {
  AnalyticsDashboardRequest,
  AnalyticsDashboardResponse,
} from '../types/analytics';

export async function getAnalyticsDashboard(
  request: AnalyticsDashboardRequest = {},
  signal?: AbortSignal,
): Promise<AnalyticsDashboardResponse> {
  const params = new URLSearchParams();
  if (request.from) params.set('from', request.from);
  if (request.to) params.set('to', request.to);
  if (request.granularity) params.set('granularity', request.granularity);
  params.set('timezone', request.timezone ?? 'Africa/Tunis');
  request.status?.forEach((value) => params.append('status', value.toString()));
  request.priority?.forEach((value) => params.append('priority', value.toString()));
  request.category?.forEach((value) => params.append('category', value.toString()));
  if (request.agentId !== undefined) params.set('agentId', request.agentId.toString());
  if (request.distributionDimension) params.set('distributionDimension', request.distributionDimension);
  params.set('topN', (request.topN ?? 5).toString());
  params.set('includeOthers', (request.includeOthers ?? true).toString());

  const response = await axiosClient.get<AnalyticsDashboardResponse>(
    `/analytics/dashboard?${params.toString()}`,
    { signal },
  );
  return response.data;
}
