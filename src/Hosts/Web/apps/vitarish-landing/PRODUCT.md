# Vitarish public site

Vitarish builds AI assistants for professional teams. The public site explains how real-time speech can become permission-aware actions, when to configure the Vitarish platform, and when Vitarish can build a specialized application around a workflow. The home voice demonstration uses a scripted scenario so visitors can see the steps before requesting a consultation.

DARMAN is the public example of a specialized application. The home and solutions pages link to its website and show the practice onboarding link when its destination is configured. The About page describes Vitarish’s work since 2019 and introduces Younes Maleki and Farzad Motallebizaade. The Contact page provides the consultation form and a Vitarish email address.

## Public routes

The root responds in the visitor’s language. The localized home, platform, solutions, about, purpose, and contact pages have directly addressable Persian and English URLs. The language switch links to the same page in the other language. Public pages use server-rendered text, navigable links, localized headings, canonical and alternate URLs, a sitemap, and JSON-LD.

The former localized capabilities URLs redirect permanently to the corresponding platform pages. Keep these redirects while previously published links and search entries may still refer to the old URLs. The Web landing app owns those aliases. The legacy purpose article stays available at its existing address for published editorial links and points to the localized purpose page as its canonical URL.

Sign-in, account, platform home, studio, and onboarding retain their existing destinations. The root and localized public pages use the stock HeroUI palette. The existing Vitarish Green palette serves the other landing app routes.

Set `VITARISH_PRODUCTION_CONSULTATION_RECIPIENT=info@vitarish.com` only after delivery to that mailbox has been verified. An unset production value keeps the form hidden and the email link visible.
