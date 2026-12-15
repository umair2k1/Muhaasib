import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { map, catchError, of } from 'rxjs';
import { AuthSignalStore } from '../auth/auth-signal-store';
import { BranchContextService } from '../branch/branch-context.service';

export interface BranchDto {
  id: string;
  code: string;
  name: string;
  isActive?: boolean;
  locationType?: string;
  maintainsCashBalance?: boolean;
  holdsInventory?: boolean;
}

export const onboardingGuard: CanActivateFn = () => {
  const authStore = inject(AuthSignalStore);
  const branchContext = inject(BranchContextService);
  const router = inject(Router);
  const http = inject(HttpClient);

  if (!authStore.isAuthenticated()) {
    return router.createUrlTree(['/login']);
  }

  return http.get<BranchDto[]>('/api/branches').pipe(
    map(branches => {
      if (!branches || branches.length === 0) {
        if (authStore.hasPermission('branches:manage')) {
          return router.createUrlTree(['/onboarding']);
        }
        return router.createUrlTree(['/awaiting-setup']);
      }

      branchContext.setBranches(branches.map(b => ({
        id: b.id,
        name: b.name,
        code: b.code,
        locationType: b.locationType,
        maintainsCashBalance: b.maintainsCashBalance,
        holdsInventory: b.holdsInventory
      })));

      const currentId = branchContext.currentBranchId();
      if (!currentId || !branches.some(b => b.id === currentId)) {
        const defaultBranchId = authStore.branchIds()[0];
        const preferred =
          (defaultBranchId && branches.find(b => b.id === defaultBranchId)) ||
          branches.find(b => b.maintainsCashBalance !== false) ||
          branches[0];
        branchContext.setCurrentBranchId(preferred.id, preferred.name);
      }

      return true;
    }),
    catchError(() => of(true))
  );
};
