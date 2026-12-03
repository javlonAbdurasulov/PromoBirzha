export interface SkeletonProps {
  width?: number | string;
  height?: number | string;
}

/** Заглушка на время загрузки: повторяет форму будущего контента вместо крутящегося спиннера. */
export function Skeleton({ width = '100%', height = 16 }: SkeletonProps) {
  return <span className="skeleton" aria-hidden="true" style={{ width, height }} />;
}
