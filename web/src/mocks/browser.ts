import { setupWorker } from 'msw/browser';
import { handlers } from './handlers';
import { seedDemoNotifications } from './notifications';
import { seedDemoOrders } from './payments';

export const worker = setupWorker(...handlers);

seedDemoNotifications();
seedDemoOrders();
