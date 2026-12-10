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
