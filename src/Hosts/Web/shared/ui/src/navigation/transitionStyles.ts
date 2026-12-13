import { navigationTransitionDocument as owner, navigationTransitionStates as states } from "./transitionContract";
import { navigationWaitingMessages } from "./navigationMessages";
import { resolvedThemeModes } from "../themeMode";
import { navigationTransitionPolicy } from "./transitionContext";

/** Critical pre-paint styling is nonced with the document, independent of app CSS chunks. */
export const navigationTransitionStyles = `
/* Shared presentation palette: deliberately identical across application themes. */
#${owner.surfaceId} {
  color-scheme: light dark;
  --navigation-background: light-dark(oklch(98% 0 0), oklch(18% 0 0));
  --navigation-foreground: light-dark(oklch(24% 0 0), oklch(94% 0 0));
  --navigation-font-sans: system-ui, sans-serif;
  position: fixed;
  inset: 0;
  z-index: 9999;
  display: grid;
  place-items: center;
  background: var(--navigation-background);
  color: var(--navigation-foreground);
  font-family: var(--navigation-font-sans);
  transition: opacity ${navigationTransitionPolicy.revealMilliseconds}ms ease-in-out;
}
#${owner.surfaceId}:lang(fa) { font-family: var(--font-ahang, var(--navigation-font-sans)); }
#${owner.statusId} {
  margin: 0;
  line-height: 1.6;
  text-align: center;
}
#${owner.surfaceId}:not([${owner.stateAttribute}="${states.Failed}"]) #${owner.statusId} {
  /* Viewport units compensate for per-origin zoom. Keep legibility bounds for narrow windows. */
  font-size: clamp(11px, 1.4vmax, 32px);
  font-weight: 500;
  text-wrap: balance;
}
@media (pointer: coarse) {
  #${owner.surfaceId}:not([${owner.stateAttribute}="${states.Failed}"]) #${owner.statusId} {
    font-size: clamp(16px, 2vmax, 24px);
  }
}
/* The highlight must never appear as a second line while host styles load. */
#${owner.statusId} .text-shimmer { position: relative; display: inline-block; }
#${owner.statusId} .text-shimmer__highlight { position: absolute; inset: 0; -webkit-text-fill-color: transparent; }
#${owner.statusId} .text-shimmer__text { color: color-mix(in srgb, currentColor 68%, transparent); }
#${owner.statusId} .text-shimmer__highlight::after {
  animation-duration: 3.6s;
  animation-delay: var(${owner.elapsedProperty}, 0ms);
}
@media (prefers-reduced-motion: no-preference) {
  @starting-style {
    #${owner.surfaceId}:is([${owner.stateAttribute}="${states.Pending}"], [${owner.stateAttribute}="${states.Departing}"]) { opacity: 0; }
  }
  #${owner.surfaceId}:not([${owner.stateAttribute}="${states.Failed}"]) #${owner.statusId} {
    animation: navigation-message-in ${navigationTransitionPolicy.revealMilliseconds}ms ease-out
      calc(${navigationTransitionPolicy.messageDelayMilliseconds}ms + var(${owner.elapsedProperty}, 0ms)) both;
  }
}
@keyframes navigation-message-in { from { opacity: 0; } to { opacity: 1; } }
#${owner.surfaceId}:is([${owner.stateAttribute}="${states.InteractionRequired}"], [${owner.stateAttribute}="${states.Ready}"]) {
  opacity: 0;
  pointer-events: none;
}
#${owner.surfaceId}[aria-busy="false"] #${owner.statusId} { animation-play-state: paused; }
#${owner.surfaceId}[${owner.modeAttribute}="${resolvedThemeModes.Dark}"] {
  color-scheme: dark;
}
#${owner.surfaceId}[${owner.modeAttribute}="${resolvedThemeModes.Light}"] { color-scheme: light; }
#${owner.surfaceId}[hidden],
#${owner.surfaceId} [hidden] { display: none; }
#${owner.surfaceId} a { text-decoration: underline; text-underline-offset: .25em; }
#${owner.surfaceId} a:focus-visible { outline: 2px solid currentColor; outline-offset: .25em; }
#${owner.surfaceId}:lang(en) [${owner.localeAttribute}="fa"],
#${owner.surfaceId}:lang(fa) [${owner.localeAttribute}="en"],
#${owner.statusId} [${owner.messageAttribute}],
#${owner.surfaceId} .vitarish-navigation-slow,
#${owner.surfaceId} .vitarish-navigation-failure { display: none; }
${navigationWaitingMessages.map((_, index) =>
  `#${owner.surfaceId}[${owner.messageAttribute}="${index}"]:not([${owner.slowAttribute}]):not([${owner.stateAttribute}="${states.Failed}"]) #${owner.statusId} [${owner.messageAttribute}="${index}"] { display: inline; }`
).join("\n")}
#${owner.surfaceId}[${owner.slowAttribute}="true"] .vitarish-navigation-slow { display: inline; }
#${owner.surfaceId}[${owner.stateAttribute}="${states.Failed}"] .vitarish-navigation-slow { display: none; }
#${owner.surfaceId}[${owner.stateAttribute}="${states.Failed}"] .vitarish-navigation-failure { display: inline; }
@media (prefers-reduced-motion: reduce) {
  #${owner.surfaceId} { transition: none; }
  #${owner.statusId} .text-shimmer__text { color: currentColor; }
}
`;
