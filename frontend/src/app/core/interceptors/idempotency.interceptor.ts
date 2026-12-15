import { HttpInterceptorFn } from '@angular/common/http';

export const IDEMPOTENT_MUTATION_PATTERNS: RegExp[] = [
  /\/pos\/checkout$/,
  /\/pos\/estimate\/[^/]+\/convert$/,
  /\/sales\/[^/]+\/payments$/,
  /\/sales\/[^/]+\/void$/,
  /\/sales\/[^/]+\/refund$/,
  /\/purchases$/,
  /\/expenses$/,
  /\/inventory\/transfers$/,
  /\/inventory\/transfers\/[^/]+\/receive$/,
  /\/inventory\/adjustments$/,
  /\/suppliers\/[^/]+\/transactions$/,
  /\/supplier-returns$/,
  /\/imports\/supplier-invoice$/,
  /\/liabilities$/,
  /\/liabilities\/[^/]+\/repayments$/,
  /\/tenant\/import$/,
];

export const idempotencyInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method !== 'POST' || !IDEMPOTENT_MUTATION_PATTERNS.some((p) => p.test(req.url))) {
    return next(req);
  }

  const existing = req.headers.get('Idempotency-Key')?.trim();
  if (existing) {
    return next(req);
  }

  const key = crypto.randomUUID();
  const clonedReq = req.clone({ setHeaders: { 'Idempotency-Key': key } });
  return next(clonedReq);
};
