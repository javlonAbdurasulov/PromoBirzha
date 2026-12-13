import {
  Baby,
  Briefcase,
  Building,
  Car,
  Clapperboard,
  Cpu,
  Drama,
  Dumbbell,
  Gamepad2,
  GraduationCap,
  Headphones,
  HeartPulse,
  type LucideIcon,
  Newspaper,
  PawPrint,
  Plane,
  Shirt,
  Sofa,
  Sparkles,
  Sun,
  UtensilsCrossed,
} from 'lucide-react';
import type { TopicCode } from '@/shared/api/types';

export interface Topic {
  code: TopicCode;
  label: string;
  icon: LucideIcon;
}

/**
 * Тематики блогеров — общий список (ADR 0026), как на сервере (`BloggerTopic`).
 * Порядок — как в ряду на главной: сначала то, что чаще ищут.
 */
export const TOPICS: readonly Topic[] = [
  { code: 'food', label: 'Еда и рестораны', icon: UtensilsCrossed },
  { code: 'lifestyle', label: 'Лайфстайл', icon: Sun },
  { code: 'beauty', label: 'Красота', icon: Sparkles },
  { code: 'fashion', label: 'Мода', icon: Shirt },
  { code: 'travel', label: 'Путешествия', icon: Plane },
  { code: 'family', label: 'Семья и дети', icon: Baby },
  { code: 'fitness', label: 'Спорт и фитнес', icon: Dumbbell },
  { code: 'health', label: 'Здоровье', icon: HeartPulse },
  { code: 'humor', label: 'Юмор', icon: Drama },
  { code: 'music', label: 'Музыка и танцы', icon: Headphones },
  { code: 'movies', label: 'Кино и сериалы', icon: Clapperboard },
  { code: 'education', label: 'Образование', icon: GraduationCap },
  { code: 'business', label: 'Бизнес и финансы', icon: Briefcase },
  { code: 'tech', label: 'Технологии', icon: Cpu },
  { code: 'auto', label: 'Авто', icon: Car },
  { code: 'gaming', label: 'Игры', icon: Gamepad2 },
  { code: 'pets', label: 'Животные', icon: PawPrint },
  { code: 'home', label: 'Дом и интерьер', icon: Sofa },
  { code: 'realEstate', label: 'Недвижимость', icon: Building },
  { code: 'cityNews', label: 'Город и новости', icon: Newspaper },
];

/** Сколько тематик блогер выбирает в анкете. */
export const MAX_TOPICS = 3;

const BY_CODE = new Map(TOPICS.map((topic) => [topic.code, topic]));

export const TOPIC_CODES: readonly TopicCode[] = TOPICS.map((topic) => topic.code);

export function isTopicCode(value: string | null | undefined): value is TopicCode {
  return value != null && BY_CODE.has(value as TopicCode);
}

export function topicLabel(code: TopicCode): string {
  return BY_CODE.get(code)?.label ?? code;
}

/** Подписи тематик по порядку выбора; неизвестные коды (новый сервер, старый фронт) пропускаем. */
export function topicLabels(codes: readonly TopicCode[] | null | undefined): string[] {
  return (codes ?? []).filter((code) => BY_CODE.has(code)).map(topicLabel);
}
