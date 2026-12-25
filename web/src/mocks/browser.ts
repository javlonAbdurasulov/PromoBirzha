import { setupWorker } from 'msw/browser';
import { mockGoogle } from './auth';
import { handlers } from './handlers';
import { seedDemoNotifications } from './notifications';
import { MOCK_BLOGGER_ID, MOCK_COMPANY_ID, seedDemoOrders } from './payments';
import { DEMO_BLOGGER_ID, DEMO_COMPANY_ID, mockVerifiedBlogger } from './profiles';
import { seedDemoOffers } from './offers';
import { seedDemoPitches } from './pitches';
import { seedDemoReports } from './reports';
import { mockSaved } from './saved';
import { seedDemoTasks } from './tasks';
import { mockCompanyReviews } from './trust';

export const worker = setupWorker(...handlers);

mockGoogle(true);
seedDemoNotifications();
seedDemoOrders();
mockCompanyReviews(DEMO_COMPANY_ID, [5, 4, 5, 5]);
mockVerifiedBlogger(MOCK_BLOGGER_ID);
seedDemoTasks();
mockSaved(MOCK_COMPANY_ID, DEMO_BLOGGER_ID, '0190f7a4-4444-7000-8000-000000000003');
seedDemoReports();
seedDemoOffers();
seedDemoPitches();
