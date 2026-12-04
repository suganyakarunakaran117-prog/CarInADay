// Friendly aliases over the types generated from the OpenAPI contract (docs/api/openapi-v1.json).
// Regenerate with `npm run gen:api` after the API changes.
import type { components } from './openapi.generated';

type S = components['schemas'];

export type CarStatus = NonNullable<S['CarStatus']>;
export type Severity = NonNullable<S['Severity']>;
export type CarSource = NonNullable<S['CarSource']>;
export type CarDetail = S['CarDetailDto'];
export type CarListItem = S['CarListItemDto'];
export type PagedCars = S['PagedResultOfCarListItemDto'];
export type Attachment = S['AttachmentDto'];
export type HistoryEntry = S['HistoryEntryDto'];
export type Dashboard = S['DashboardDto'];
export type UserOption = S['UserOptionDto'];
export type CurrentUser = S['CurrentUserDto'];
export type TransitionOption = S['TransitionOptionDto'];
export type CreateCarRequest = S['CreateCarRequest'];
export type UpdateCarRequest = S['UpdateCarRequest'];

export const CAR_STATUSES: CarStatus[] = [
  'Draft', 'Open', 'Containment', 'RootCauseAnalysis', 'CorrectiveAction', 'Verification', 'Closed', 'Cancelled',
];
export const SEVERITIES: Severity[] = ['Low', 'Medium', 'High', 'Critical'];
export const SOURCES: CarSource[] = ['InternalAudit', 'CustomerComplaint', 'ProductionNonconformance', 'Supplier'];

export const STATUS_LABELS: Record<CarStatus, string> = {
  Draft: 'Draft',
  Open: 'Open',
  Containment: 'Containment',
  RootCauseAnalysis: 'Root cause analysis',
  CorrectiveAction: 'Corrective action',
  Verification: 'Verification',
  Closed: 'Closed',
  Cancelled: 'Cancelled',
};

export const SOURCE_LABELS: Record<CarSource, string> = {
  InternalAudit: 'Internal Audit',
  CustomerComplaint: 'Customer Complaint',
  ProductionNonconformance: 'Production Nonconformance',
  Supplier: 'Supplier',
};

export const FIELD_LABELS: Record<string, string> = {
  title: 'Title',
  description: 'Description',
  source: 'Source',
  severity: 'Severity',
  plant: 'Plant',
  line: 'Line',
  partNumber: 'Part number',
  ownerId: 'Owner',
  approverId: 'Approver',
  dueDate: 'Due date',
  containmentAction: 'Containment action',
  rootCause: 'Root cause',
  correctiveActionPlan: 'Corrective action plan',
  verificationNotes: 'Verification notes',
  comment: 'Comment',
  attachment: 'Attachment',
};

/** The workflow field that belongs to each working status (the UI asks for it before moving on). */
export const STEP_FIELD: Partial<Record<CarStatus, keyof UpdateCarRequest>> = {
  Containment: 'containmentAction',
  RootCauseAnalysis: 'rootCause',
  CorrectiveAction: 'correctiveActionPlan',
  Verification: 'verificationNotes',
};
