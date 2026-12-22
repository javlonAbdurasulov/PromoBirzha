import { setupWorker } from 'msw/browser';
import { handlers } from './handlers';
import { seedDemoNotifications } from './notifications';
import { MOCK_BLOGGER_ID, seedDemoOrders } from './payments';
import { DEMO_COMPANY_ID, mockVerifiedBlogger } from './profiles';
import { seedDemoTasks } from './tasks';
import { mockCompanyReviews } from './trust';

export const worker = setupWorker(...handlers);

seedDemoNotifications();
seedDemoOrders();
mockCompanyReviews(DEMO_COMPANY_ID, [5, 4, 5, 5]);
mockVerifiedBlogger(MOCK_BLOGGER_ID);
seedDemoTasks();
