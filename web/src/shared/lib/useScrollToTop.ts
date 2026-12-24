import { useLayoutEffect } from 'react';
import { useLocation, useNavigationType } from 'react-router';

/**
 * Новая страница открывается сверху, а не там, где была прокручена прежняя. «Назад» и «Вперёд» не трогаем: браузер сам
 * возвращает на прежнее место. Вкладки и фильтры меняют только параметры адреса — прокрутка остаётся.
 */
export function useScrollToTop(): void {
  const { pathname } = useLocation();
  const type = useNavigationType();
  useLayoutEffect(() => {
    if (type !== 'POP') window.scrollTo(0, 0);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- только при смене страницы
  }, [pathname]);
}
