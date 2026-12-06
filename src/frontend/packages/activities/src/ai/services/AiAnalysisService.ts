import type { AiAnalysisType, AiReport, AiReportSummary, TriggerAnalysisRequest } from '../types';
import { editionSlot } from '../../edition/registry';

/** What SpecDetailView uses of AI analysis, in every edition. */
export interface AiAnalysisClient {
  getReportsByTarget(targetId: string, type?: AiAnalysisType): Promise<AiReportSummary[]>;
  getReportById(reportId: string): Promise<AiReport>;
  triggerAnalysis(request: TriggerAnalysisRequest): Promise<AiReport>;
}

function createUnavailableAiAnalysis(): AiAnalysisClient {
  return {
    async getReportsByTarget(
      _targetId: string,
      _type?: AiAnalysisType
    ): Promise<AiReportSummary[]> {
      return [];
    },
    async getReportById(_reportId: string): Promise<AiReport> {
      throw new Error('AI reports are unavailable in this edition.');
    },
    async triggerAnalysis(_request: TriggerAnalysisRequest): Promise<AiReport> {
      throw new Error('AI analysis is unavailable in this edition.');
    },
  };
}

export function createAiAnalysisService(tenantId: string, projectId: string): AiAnalysisClient {
  return (
    editionSlot('createAiAnalysisService')?.(tenantId, projectId) ?? createUnavailableAiAnalysis()
  );
}

export function resetAiAnalysisService(): void {
  editionSlot('resetAiAnalysisService')?.();
}
