import { describe, expect, it, vi } from 'vitest';
import { axiosClient } from '../api/axiosClient';
import { getReport, getSlaRiskTickets } from '../api/reportApi';

describe('getReport', () => {
  it('defaults report requests to the Tunis business timezone', async () => {
    const get = vi.spyOn(axiosClient, 'get').mockResolvedValue({ data: { metadata: { dataScope: 'REPORT_SNAPSHOT' } } } as never);

    await getReport({ from: '2026-01-01', to: '2026-01-31' });

    expect(get).toHaveBeenCalledWith(
      '/report?from=2026-01-01&to=2026-01-31&timeZone=Africa%2FTunis',
      { timeout: 120000 },
    );
    get.mockRestore();
  });

  describe('getSlaRiskTickets', () => {
    it('requests a page by report run id without re-sending report filters', async () => {
      const get = vi.spyOn(axiosClient, 'get').mockResolvedValue({ data: {} } as never);

      await getSlaRiskTickets({
        reportRunId: 'run-123',
        from: '2026-01-01',
        timezone: 'UTC',
        riskTicketPage: 2,
        riskTicketPageSize: 10,
      });

      expect(get).toHaveBeenCalledWith(
        '/report/risk-tickets?reportRunId=run-123&riskTicketPage=2&riskTicketPageSize=10',
        { signal: undefined, timeout: 120000 },
      );
      get.mockRestore();
    });

    it('rejects page requests without a report run id', async () => {
      const get = vi.spyOn(axiosClient, 'get');

      await expect(getSlaRiskTickets({ riskTicketPage: 2 })).rejects.toThrow(/identifiant de génération/);
      expect(get).not.toHaveBeenCalled();
      get.mockRestore();
    });
  });

  it('serializes report filters using the backend query contract', async () => {
    const response = { data: { metadata: { dataScope: 'REPORT_SNAPSHOT' } } };
    const get = vi.spyOn(axiosClient, 'get').mockResolvedValue(response as never);

    await getReport({
      from: '2026-01-01',
      to: '2026-01-31',
      timezone: 'UTC',
      status: [4, 6],
      priority: [2],
      category: [1, 3],
      agentId: 12,
    });

    expect(get).toHaveBeenCalledWith(
      '/report?from=2026-01-01&to=2026-01-31&timeZone=UTC&status=4&status=6&priority=2&category=1&category=3&agentId=12',
      { timeout: 120000 },
    );
    get.mockRestore();
  });

  it('coalesces identical concurrent requests', async () => {
    const response = { data: { metadata: { dataScope: 'REPORT_SNAPSHOT' } } };
    const get = vi.spyOn(axiosClient, 'get').mockResolvedValue(response as never);

    const [first, second] = await Promise.all([
      getReport({ timezone: 'UTC', riskTicketPageSize: 10 }),
      getReport({ timezone: 'UTC', riskTicketPageSize: 10 }),
    ]);

    expect(get).toHaveBeenCalledTimes(1);
    expect(first).toBe(response.data);
    expect(second).toBe(response.data);
    get.mockRestore();
  });
});
