import { axiosClient } from './axiosClient';
import {
  DashboardPredictifDTO,
  SatisfactionDashboardResponse,
  TicketPredictionsDto,
  RankingSummaryResponse,
  PipelineMetadataDTO,
  SatisfactionTicketQuery,
} from '../types/predictions';
import type {
  CriticalPriorityNotificationsResponse,
  SlaPredictionDashboardResponse,
  SlaRiskTicketQuery,
} from '../types/slaPrediction';

const useDebugApi = import.meta.env.DEV;

function buildEndpoint(path: string, controller: 'Predictions' | 'MlTraining' = 'Predictions') {
  if (controller === 'MlTraining' && useDebugApi) {
    return `debug/${path}`;
  }

  return `${controller}/${path}`;
}

export const predictionsApi = {
  getDashboard: async (signal?: AbortSignal): Promise<DashboardPredictifDTO> => {
    const response = await axiosClient.get<DashboardPredictifDTO>(buildEndpoint('dashboard'), { signal });
    return response.data;
  },

  getSlaDashboard: async (
    query: Partial<SlaRiskTicketQuery> = {},
    signal?: AbortSignal,
  ): Promise<SlaPredictionDashboardResponse> => {
    const response = await axiosClient.get<SlaPredictionDashboardResponse>(
      buildEndpoint('sla-dashboard'),
      { params: query, signal },
    );
    return response.data;
  },

  getCriticalPriorityNotifications: async (
    weekStartUtc: string,
    signal?: AbortSignal,
  ): Promise<CriticalPriorityNotificationsResponse> => {
    const response = await axiosClient.get<CriticalPriorityNotificationsResponse>(
      buildEndpoint('critical-priority-notifications'),
      { params: { weekStartUtc }, signal },
    );
    return response.data;
  },

  getSatisfactionDashboard: async (query: SatisfactionTicketQuery = {}, signal?: AbortSignal): Promise<SatisfactionDashboardResponse> => {
    const response = await axiosClient.get<SatisfactionDashboardResponse>(buildEndpoint('satisfaction-dashboard'), { params: query, signal });
    return response.data;
  },

  getTicketPredictions: async (ticketId: number): Promise<TicketPredictionsDto> => {
    const response = await axiosClient.get<TicketPredictionsDto>(buildEndpoint(`tickets/${ticketId}/predictions`));
    return response.data;
  },

  getRanking: async (topN: number = 0, signal?: AbortSignal): Promise<RankingSummaryResponse> => {
    const response = await axiosClient.get<RankingSummaryResponse>(buildEndpoint(`ranking?topN=${topN}`), { signal });
    return response.data;
  },

  trainAll: async (): Promise<{ message: string }> => {
    const response = await axiosClient.post<{ message: string }>(buildEndpoint('train-all', 'MlTraining'));
    return response.data;
  },

  trainSpecific: async (modelName: string): Promise<{ message: string }> => {
    const response = await axiosClient.post<{ message: string }>(buildEndpoint(`train/${encodeURIComponent(modelName)}`, 'MlTraining'));
    return response.data;
  },

  listPipelines: async (): Promise<PipelineMetadataDTO[]> => {
    const response = await axiosClient.get<PipelineMetadataDTO[]>(buildEndpoint('pipelines', 'MlTraining'));
    return response.data;
  },

  getDiagnosticsFeatures: async (ids: number[]): Promise<any> => {
    if (!useDebugApi) throw new Error('Debug API not available in production');
    const response = await axiosClient.post<any>('debug/diagnostics/features', { ids });
    return response.data;
  },

};
