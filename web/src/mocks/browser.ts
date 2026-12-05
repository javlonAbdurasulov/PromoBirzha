import { setupWorker } from 'msw/browser';
import { handlers } from './handlers';
import { seedDemoNotifications } from './notifications';

export const worker = setupWorker(...handlers);

seedDemoNotifications();
