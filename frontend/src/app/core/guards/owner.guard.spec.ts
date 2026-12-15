import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { ownerGuard } from './owner.guard';
import { AuthSignalStore } from '../auth/auth-signal-store';

describe('ownerGuard', () => {
  let authStore: AuthSignalStore;
  const dummyRoute = {} as ActivatedRouteSnapshot;
  const dummyState = {} as RouterStateSnapshot;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [AuthSignalStore, provideRouter([])]
    });
    authStore = TestBed.inject(AuthSignalStore);
  });

  it('allows route activation when user is authenticated Owner', () => {
    authStore.setAuthenticated({
      accessToken: 'owner-tok',
      expiresAt: '2026-12-31T00:00:00Z',
      userId: 'u-1',
      displayName: 'Owner',
      tenantId: 't-1',
      allBranches: true,
      branchIds: [],
      permissions: ['users:manage'],
      isOwner: true
    });

    const result = TestBed.runInInjectionContext(() => ownerGuard(dummyRoute, dummyState));
    expect(result).toBe(true);
  });

  it('redirects non-owner authenticated user to /pos', () => {
    authStore.setAuthenticated({
      accessToken: 'worker-tok',
      expiresAt: '2026-12-31T00:00:00Z',
      userId: 'u-2',
      displayName: 'Cashier',
      tenantId: 't-1',
      allBranches: true,
      branchIds: [],
      permissions: ['pos:checkout'],
      isOwner: false
    });

    const result = TestBed.runInInjectionContext(() => ownerGuard(dummyRoute, dummyState));
    expect(result instanceof UrlTree).toBe(true);
    expect((result as UrlTree).toString()).toBe('/pos');
  });

  it('redirects unauthenticated user to /login', () => {
    authStore.clear();
    const result = TestBed.runInInjectionContext(() => ownerGuard(dummyRoute, dummyState));
    expect(result instanceof UrlTree).toBe(true);
    expect((result as UrlTree).toString()).toBe('/login');
  });
});
