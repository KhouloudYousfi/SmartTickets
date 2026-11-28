import { axiosClient } from './axiosClient';
import { ReportRequest, ReportResponse, ReportPredictiveSla } from '../types/report';
import { BUSINESS_TIME_ZONE } from '../utils/dateFormatting';

const REPORT_REQUEST_TIMEOUT_MS = 120_000;
const inFlightReports = new Map<string, Promise<ReportResponse>>();

export async function getReport(request: ReportRequest = {}, signal?: AbortSignal): Promise<ReportResponse> {
  const params = new URLSearchParams();
  if (request.from) params.set('from', request.from);
  if (request.to) params.set('to', request.to);
  params.set('timeZone', request.timezone ?? BUSINESS_TIME_ZONE);
  request.status?.forEach((value) => params.append('status', value.toString()));
  request.priority?.forEach((value) => params.append('priority', value.toString()));
  request.category?.forEach((value) => params.append('category', value.toString()));
  if (request.agentId != null) params.set('agentId', request.agentId.toString());
  if (request.riskTicketPage != null) params.set('riskTicketPage', request.riskTicketPage.toString());
  if (request.riskTicketPageSize != null) params.set('riskTicketPageSize', request.riskTicketPageSize.toString());
  if (request.riskTicketSearch) params.set('riskTicketSearch', request.riskTicketSearch);

  const query = params.toString();
  const url = query ? `/report?${query}` : '/report';
  if (signal) {
    const response = await axiosClient.get<ReportResponse>(url, {
      signal,
      timeout: REPORT_REQUEST_TIMEOUT_MS,
    });
    return response.data;
  }

  const existingRequest = inFlightReports.get(url);
  if (existingRequest) return existingRequest;

  const reportRequest = axiosClient
    .get<ReportResponse>(url, { timeout: REPORT_REQUEST_TIMEOUT_MS })
    .then((response) => response.data)
    .finally(() => {
      if (inFlightReports.get(url) === reportRequest) inFlightReports.delete(url);
    });
  inFlightReports.set(url, reportRequest);
  return reportRequest;
}

export async function getSlaRiskTickets(
  request: ReportRequest = {},
  signal?: AbortSignal,
): Promise<ReportPredictiveSla> {
  const params = new URLSearchParams();
  if (request.from) params.set('from', request.from);
  if (request.to) params.set('to', request.to);
  params.set('timeZone', request.timezone ?? BUSINESS_TIME_ZONE);
  request.status?.forEach((value) => params.append('status', value.toString()));
  request.priority?.forEach((value) => params.append('priority', value.toString()));
  request.category?.forEach((value) => params.append('category', value.toString()));
  if (request.agentId != null) params.set('agentId', request.agentId.toString());
  if (request.riskTicketPage != null) params.set('riskTicketPage', request.riskTicketPage.toString());
  if (request.riskTicketPageSize != null) params.set('riskTicketPageSize', request.riskTicketPageSize.toString());
  if (request.riskTicketSearch) params.set('riskTicketSearch', request.riskTicketSearch);

  const response = await axiosClient.get<ReportPredictiveSla>(
    `/report/risk-tickets${params.size > 0 ? `?${params.toString()}` : ''}`,
    { signal, timeout: REPORT_REQUEST_TIMEOUT_MS },
  );
  return response.data;
}
