import { lazy, Suspense, type ComponentType, type ReactNode } from 'react';
import type { RouteObject } from 'react-router';
import { AppShell, NotFoundPage } from './AppShell';
import { CabinetLayout } from './CabinetLayout';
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
const tasks = () => import('@/pages/tasks/TasksPage');
const orders = () => import('@/pages/orders/OrdersPage');
const order = () => import('@/pages/orders/OrderPage');

/** Карта маршрутов. Доступ: GuestOnly — только гости, RequireAuth — вошедшие, RequireRole — нужная роль. */
export const routes: RouteObject[] = [
  // Витрина дизайн-системы — только при разработке; в сборку для прода её маршрут не попадает.
  ...(import.meta.env.DEV ? [{ path: 'dev/system', element: page(() => import('@/pages/SystemPage'), 'SystemPage') }] : []),
  {
    element: <AppShell />,
    children: [
      { index: true, element: page(() => import('@/pages/home/HomePage'), 'HomePage') },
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
          { path: 'companies/:profileId', element: page(() => import('@/pages/public/CompanyPublicPage'), 'CompanyPublicPage') },
          { path: 'notifications', element: page(() => import('@/pages/notifications/NotificationsPage'), 'NotificationsPage') },
          {
            // Кабинет: разделы слева — профиль, настройки аккаунта, выход.
            element: <CabinetLayout />,
            children: [
              { path: 'account/security', element: page(account, 'SecurityPage') },
              { path: 'account/data', element: page(() => import('@/pages/account/DataPage'), 'DataPage') },
              {
                path: 'settings/notifications',
                element: page(() => import('@/pages/notifications/NotificationSettingsPage'), 'NotificationSettingsPage'),
              },
              {
                element: <RequireRole roles={['blogger']} />,
                children: [
                  { path: 'blogger', element: page(blogger, 'BloggerCabinetPage') },
                  { path: 'blogger/channels', element: page(blogger, 'BloggerChannelsPage') },
                  { path: 'blogger/calendar', element: page(blogger, 'BloggerCalendarPage') },
                  { path: 'blogger/stats', element: page(() => import('@/pages/blogger/StatsPage'), 'BloggerStatsPage') },
                ],
              },
              {
                element: <RequireRole roles={['company']} />,
                children: [
                  { path: 'company', element: page(company, 'CompanyCabinetPage') },
                  { path: 'company/requisites', element: page(company, 'CompanyRequisitesPage') },
                ],
              },
            ],
          },
          { element: <RequireRole roles={['company', 'blogger']} />, children: [{ path: 'wallet/top-ups/:topUpId', element: page(topUp, 'TopUpPage') }] },
          {
            element: <RequireRole roles={['blogger', 'company']} />,
            children: [
              { path: 'wallet', element: page(wallet, 'WalletPage') },
              { path: 'offers', element: page(() => import('@/pages/offers/OffersPage'), 'OffersPage') },
              { path: 'offers/:offerId', element: page(() => import('@/pages/offers/OfferPage'), 'OfferPage') },
              { path: 'pitches/:pitchId', element: page(() => import('@/pages/offers/PitchPage'), 'PitchPage') },
              { path: 'my-bloggers', element: page(() => import('@/pages/saved/MyBloggersPage'), 'MyBloggersPage') },
              { path: 'tasks', element: page(tasks, 'TasksPage') },
              { path: 'tasks/:taskId', element: page(() => import('@/pages/tasks/TaskPage'), 'TaskPage') },
              { path: 'orders', element: page(orders, 'OrdersPage') },
              { path: 'orders/:orderId', element: page(order, 'OrderPage') },
              { path: 'orders/:orderId/report', element: page(() => import('@/pages/orders/AdReportPage'), 'AdReportPage') },
            ],
          },
          {
            element: <RequireRole roles={['company']} />,
            children: [{ path: 'tasks/new', element: page(() => import('@/pages/tasks/TaskFormPage'), 'TaskFormPage') }],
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
