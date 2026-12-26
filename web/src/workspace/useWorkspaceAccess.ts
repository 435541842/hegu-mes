import { computed, ref, type Ref } from 'vue';
import type { Row } from '../api';
import { nav } from './navigation';

// Navigation only. API and data-scope checks remain authoritative.
const management = ['admin', 'leader', 'viewer'];
const warehouse = [...management, 'warehouse'];
const quality = [...management, 'qc'];
const equipment = [...management, 'operator'];
const finance = ['admin', 'viewer'];
const roles: Record<string, readonly string[]> = {
  process: [...quality, 'warehouse', 'worker', 'operator', 'data'],
  ebr: [...quality, 'worker', 'operator'],
  mdm: [...management, 'data'],
  group: warehouse, purchase: warehouse, delivery: warehouse, spares: warehouse, wms: warehouse,
  incoming: [...warehouse, 'qc'],
  plm: quality, qstandards: quality, qms: quality, qanalysis: quality,
  equipment, oee: equipment, telemetry: equipment,
  decisions: management, energy: management, overview: management, performance: management,
  aps: management, sourcing: management, sales: management,
  finance, costing: finance, receivables: finance, profit: finance, erp: finance,
  hr: ['admin', 'leader'], payroll: ['admin'], security: ['admin'], automation: ['admin'],
};
function visibleTo(role: string, menu: string) {
  if (menu === 'workflow') return role !== 'viewer';
  return roles[menu]?.includes(role) ?? true;
}

interface Context {
  session: Ref<Row>;
  s: Ref<Row>;
}

export function useWorkspaceAccess({ session, s }: Context) {
  const onsite = computed(
    () => session.value.onsite === true || session.value.demo === true,
  );
  const managed = computed(() => session.value.roleKey === 'custom');
  const accessTime = ref(Date.now());
  const liveRoles = computed<Row[]>(() =>
    (s.value.access?.roles || []).filter(
      (r: Row) => !r.until || Date.parse(r.until) > accessTime.value,
    ),
  );
  const purchaseRead = computed(() =>
    managed.value
      ? liveRoles.value.some((r) => r.menus.includes('purchase'))
      : visibleTo(session.value.roleKey, 'purchase'),
  );
  const purchaseWrite = computed(() =>
    managed.value
      ? allowed('poCreate')
      : ['warehouse', 'leader', 'admin'].includes(session.value.roleKey),
  );
  const visibleNav = computed(() =>
    nav.filter((item) =>
      managed.value
        ? liveRoles.value.some((r) => r.menus.includes(item.k))
        : !item.customOnly && visibleTo(session.value.roleKey, item.k),
    ),
  );
  const hasMenu = (k: string) =>
    !managed.value || visibleNav.value.some((n) => n.k === k);
  const workSession = computed(() =>
    managed.value
      ? {
          ...session.value,
          can: allowed,
          menu: hasMenu,
          grants: liveRoles.value,
        }
      : session.value,
  );
  function allowed(k: string): boolean {
    if (managed.value) {
      if (k === 'preview')
        return onsite.value && (allowed('printcheck') || allowed('poReceive'));
      const code = ['settle', 'hold'].includes(k) ? 'reserve' : k;
      return !!(
        (onsite.value ||
          code === 'exportTask' ||
          session.value.management?.includes(code)) &&
        s.value.access?.actions.includes(code) &&
        liveRoles.value.some((r) => r.actions.includes(code))
      );
    }
    return (
      onsite.value || session.value.management?.includes(k) || k === 'slip'
    );
  }
  const canManage = computed(() =>
    ['admin', 'leader', 'viewer', 'qc'].includes(session.value.roleKey),
  );
  const canScan = computed(
    () =>
      onsite.value &&
      ['admin', 'leader', 'worker', 'operator'].includes(session.value.roleKey),
  );
  const canTransfer = computed(
    () => canManage.value || session.value.roleKey === 'warehouse',
  );
  const canImport = computed(
    () => onsite.value && session.value.roleKey === 'admin',
  );
  const canReconcile = computed(
    () =>
      onsite.value &&
      (session.value.roleKey === 'admin' ||
        (session.value.roleKey === 'leader' &&
          (session.value.simulation
            ? s.value.supervisor
            : session.value.emergency))),
  );
  const canCleanQueue = computed(() =>
    managed.value ? onsite.value && allowed('reconcile') : canReconcile.value,
  );
  return {
    onsite,
    managed,
    accessTime,
    liveRoles,
    purchaseRead,
    purchaseWrite,
    visibleNav,
    hasMenu,
    workSession,
    allowed,
    canManage,
    canScan,
    canTransfer,
    canImport,
    canReconcile,
    canCleanQueue,
  };
}
