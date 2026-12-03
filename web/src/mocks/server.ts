import { setupServer } from 'msw/node';
import { handlers } from './handlers';

/** Те же заглушки для тестов в Node (Vitest). */
export const server = setupServer(...handlers);
