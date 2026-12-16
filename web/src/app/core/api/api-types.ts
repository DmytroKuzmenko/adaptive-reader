import type { components } from './schema';

// Aliases over the generated OpenAPI types (run `npm run api:types` after an API change).
export type DocumentSummary = components['schemas']['DocumentSummaryResponse'];
export type DocumentDetail = components['schemas']['DocumentResponse'];
export type SectionSummary = components['schemas']['SectionSummaryResponse'];
export type Section = components['schemas']['SectionResponse'];
export type Sentence = components['schemas']['SentenceResponse'];
export type CreateDocumentRequest = components['schemas']['CreateDocumentRequest'];
export type CreatedDocument = components['schemas']['CreatedDocumentResponse'];
export type Progress = components['schemas']['ProgressResponse'];
export type SaveProgressRequest = components['schemas']['SaveProgressRequest'];
export type Me = components['schemas']['MeResponse'];
export type UpdateSettingsRequest = components['schemas']['UpdateSettingsRequest'];
export type EncounterMark = components['schemas']['EncounterMarkResponse'];
export type SaveVocabularyResponse = components['schemas']['SaveVocabularyResponse'];
export type Explanation = components['schemas']['ExplanationResponse'];
export type Features = components['schemas']['FeaturesResponse'];
export type ExplanationKind = 'word' | 'phrase' | 'sentence';

/**
 * Events of `POST /api/explanations/stream` (MVP_SPEC S12). Server-Sent Events are not described by the OpenAPI
 * document, so these mirror `ExplanationFieldEvent`, `ExplanationErrorEvent`, and `ExplanationResponse` by hand.
 */
export type ExplanationStreamEvent =
  | { type: 'field'; name: string; value: string | null }
  | { type: 'reset' }
  | { type: 'done'; explanation: Explanation }
  | { type: 'error'; code: string; message: string };
export type AiUsage = components['schemas']['AiUsageResponse'];
export type VocabularyListItem = components['schemas']['VocabularyListItemResponse'];
export type VocabularyPage = components['schemas']['VocabularyPageResponse'];
export type VocabularyItem = components['schemas']['VocabularyItemResponse'];
export type Encounter = components['schemas']['EncounterResponse'];
export type VocabularyStatus = 'Learning' | 'Known';
export type Clip = components['schemas']['ClipResponse'];
