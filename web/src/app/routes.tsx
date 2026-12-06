import { lazy, Suspense, type ComponentType, type ReactNode } from 'react';
import type { RouteObject } from 'react-router';
import { AppShell, NotFoundPage } from './AppShell';
import { GuestOnly, PageLoader, RequireAuth, RequireRole } from './guards';

/**
 * Страницы грузятся по мере перехода: витрина, формы входа (zod, react-hook-form) и кабинет
 * не тянутся все в первый запрос.
 */
function page<T extends Record<string, ComponentType>>(load: () => Promise<T>, name: keyof T): ReactNode {
  const Page = lazy(async () => ({ default: (await load())[name] as ComponentType }));
  return (
    <Suspense fallback={<PageLoader />}>
      <Page />
    </Suspense>
  );
}

const auth = () => import('@/pages/auth');
const account = () => import('@/pages/account/SecurityPage');
const cabinet = () => import('@/pages/cabinet/CabinetPages');
const blogger = () => import('@/pages/blogger/BloggerCabinetPage');
const company = () => import('@/pages/company/CompanyCabinetPage');
const wallet = () => import('@/pages/wallet/WalletPage');
const topUp = () => import('@/pages/wallet/TopUpPage');
const orders = () => import('@/pages/orders/OrdersPage');
const order = () => import('@/pages/orders/OrderPage');

/** Карта маршрутов. Доступ: GuestOnly — только гости, RequireAuth — вошедшие, RequireRole — нужная роль. */
export const routes: RouteObject[] = [
  { index: true, element: page(() => import('@/pages/SystemPage'), 'SystemPage') },
  {
    element: <AppShell />,
    children: [
      {
        element: <GuestOnly />,
        children: [
          { path: 'login', element: page(auth, 'LoginPage') },
          { path: 'register', element: page(auth, 'RegisterPage') },
          { path: 'forgot-password', element: page(auth, 'ForgotPasswordPage') },
        ],
      },
      { path: 'register/check-email', element: page(auth, 'CheckEmailPage') },
      { path: 'confirm-email', element: page(auth, 'ConfirmEmailPage') },
      { path: 'reset-password', element: page(auth, 'ResetPasswordPage') },
      { path: 'confirm-email-change', element: page(auth, 'ConfirmEmailChangePage') },
      { path: 'catalog', element: page(() => import('@/pages/catalog/CatalogPage'), 'CatalogPage') },
      { path: 'bloggers/:profileId', element: page(() => import('@/pages/public/BloggerPublicPage'), 'BloggerPublicPage') },
      { path: 'legal/terms', element: page(() => import('@/pages/legal/LegalPage'), 'TermsPage') },
      { path: 'legal/privacy', element: page(() => import('@/pages/legal/LegalPage'), 'PrivacyPage') },
      {
        element: <RequireAuth />,
        children: [
          { path: 'account/security', element: page(account, 'SecurityPage') },
          { path: 'notifications', element: page(() => import('@/pages/notifications/NotificationsPage'), 'NotificationsPage') },
          {
            path: 'settings/notifications',
            element: page(() => import('@/pages/notifications/NotificationSettingsPage'), 'NotificationSettingsPage'),
          },
          { element: <RequireRole roles={['blogger']} />, children: [{ path: 'blogger', element: page(blogger, 'BloggerCabinetPage') }] },
          {
            element: <RequireRole roles={['company']} />,
            children: [
              { path: 'company', element: page(company, 'CompanyCabinetPage') },
              { path: 'wallet/top-ups/:topUpId', element: page(topUp, 'TopUpPage') },
            ],
          },
          {
            element: <RequireRole roles={['blogger', 'company']} />,
            children: [
              { path: 'wallet', element: page(wallet, 'WalletPage') },
              { path: 'orders', element: page(orders, 'OrdersPage') },
              { path: 'orders/:orderId', element: page(order, 'OrderPage') },
            ],
          },
          {
            element: <RequireRole roles={['admin', 'moderator']} />,
            children: [
              { path: 'admin', element: page(cabinet, 'AdminHomePage') },
              { path: 'admin/disputes/:orderId', element: page(() => import('@/pages/admin/DisputePage'), 'DisputePage') },
            ],
          },
        ],
      },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
];
