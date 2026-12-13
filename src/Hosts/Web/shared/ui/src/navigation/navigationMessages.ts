/** Shared copy also available before React and its localization provider hydrate. */
export const navigationTransitionMessages = {
  en: {
    waiting: "Getting ready",
    slow: "Still loading",
    recovery: "We couldn’t finish opening this page. Start a fresh sign-in or return home.",
    signIn: "Sign in again",
    home: "Return home",
    noScript: "JavaScript is needed to complete secure sign-in. Enable it, then start again.",
  },
  fa: {
    waiting: "در حال آماده‌سازی",
    slow: "هنوز در حال بارگذاری",
    recovery: "باز کردن این صفحه کامل نشد. دوباره وارد شوید یا به خانه برگردید.",
    signIn: "ورود دوباره",
    home: "بازگشت به خانه",
    noScript: "برای تکمیل ورود امن، جاوااسکریپت را فعال کنید و دوباره وارد شوید.",
  },
} as const;

/** A single attempt selects the same phrase in every document, including before hydration. */
export const navigationWaitingMessages = [
  { en: navigationTransitionMessages.en.waiting, fa: navigationTransitionMessages.fa.waiting },
  { en: "Opening your page", fa: "در حال باز کردن صفحه" },
  { en: "Loading your page", fa: "در حال بارگذاری صفحه" },
] as const;
