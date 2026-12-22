import { setupWorker } from 'msw/browser';
import { handlers } from './handlers';
import { seedDemoNotifications } from './notifications';
import { seedDemoOrders } from './payments';
import { DEMO_COMPANY_ID } from './profiles';
import { mockCompanyReviews } from './trust';

export const worker = setupWorker(...handlers);

seedDemoNotifications();
seedDemoOrders();
mockCompanyReviews(DEMO_COMPANY_ID, [5, 4, 5, 5]);
