type Topic = readonly [title: string, description: string];

const en = {
  navigation: "Main navigation", closeMenu: "Close navigation", footerNavigation: "Explore Vitarish", theme: "Switch color theme",
  signIn: "Sign in", consult: "Request a consultation", explore: "Explore the platform",
  problemsTitle: "Make everyday work easier",
  problems: [
    ["Too many forms", "Say what happened once. Have the assistant prepare the fields for you to review."],
    ["Scattered information", "Ask a question and find answers in the records and tools you’re allowed to use."],
    ["Repetitive admin", "Turn routine notes, updates and follow-ups into actions your team can confirm."],
    ["Hard-to-coordinate handoffs", "Capture who owns the next step so work can move across teams."],
    ["Lost priorities", "Bring deadlines and open decisions back into view before they fall through the cracks."],
    ["Software that doesn’t fit", "Give people a way to work that matches the process they actually follow."],
  ] satisfies Topic[],
  solutionsTitle: "Engineering for the way you work",
  solutionsDescription: "We help you define the outcome, configure Vitarish around your existing systems, or build a specialized application when the work calls for one.",
  solutionsLink: "Explore specialized solutions",
  example: "Specialized application", darman: "A workspace for clinics to coordinate visits and the daily work around patient care.",
  darmanLink: "Explore DARMAN",
  ctaTitle: "Start with a workflow you want to improve",
  ctaDescription: "Tell us how the work gets done today, where it slows down, and what a better outcome would look like.",
  emailLead: "You can also reach the VORN team by email.",
  pages: {
    home: { label: "Home", title: "Speak naturally. Get work done.", description: "We’re building the next generation of professional AI assistants. Tell Vitarish what you need in real time. Your assistant can check the details, prepare changes and act within the permissions you set.", topics: [] },
    platform: { label: "Platform", title: "The Vitarish platform", description: "A voice-first platform for turning everyday requests into work your team can review and carry out.", topics: [
      ["Speak in your own words", "Describe the update, question or next step in real time. The assistant uses the context available to your workspace to prepare the next action."],
      ["Keep control of what happens", "Access follows existing permissions. Where a workflow calls for approval, review the proposed action before it is carried out."],
      ["Connect the work", "Bring search, notes, tasks, scheduling and follow-ups together in the workflows you choose to configure."],
    ] },
    solutions: { label: "Specialized solutions", title: "Build around the work you do", description: "We help teams choose where an assistant can make a measurable difference and engineer the right fit for their workflow.", topics: [
      ["Configure Vitarish", "Connect the tools you use and define what the assistant can do, who can ask for it, and which actions need review."],
      ["Build a specialized application", "When a workflow needs dedicated screens, data or controls, we design and engineer an application around those needs."],
      ["Start with the outcome", "Walk through a real case with us. Agree on a small first workflow and how to assess it before expanding."],
    ] },
    about: { label: "About", title: "VORN, the company behind Vitarish", description: "Since 2019, VORN has built practical software for the way teams work.", topics: [] },
    purpose: { label: "Purpose", title: "Make software fit the work", description: "People should be able to describe what they need in their own words and stay in control of what happens next.", topics: [
      ["Start with a real task", "We start by understanding the people doing the work, the tools they depend on, and where the process slows them down."],
      ["Keep responsibility clear", "An assistant should make proposed changes visible and respect the permissions and approvals the team relies on."],
    ] },
    contact: { label: "Contact", title: "Request a consultation", description: "Describe the work you want to improve. We’ll use that context to discuss a practical first step with you.", topics: [] },
  },
};

const fa: typeof en = {
  navigation: "ناوبری اصلی", closeMenu: "بستن ناوبری", footerNavigation: "بخش‌های ویتاریش", theme: "تغییر حالت نمایش",
  signIn: "ورود", consult: "درخواست مشاوره", explore: "آشنایی با پلتفرم",
  problemsTitle: "کارهای روزمره را ساده‌تر کنید",
  problems: [
    ["فرم‌های زیاد", "یک بار توضیح دهید چه اتفاقی افتاده است. دستیار فیلدها را برای بازبینی شما آماده می‌کند."],
    ["اطلاعات پراکنده", "سؤال بپرسید و پاسخ را در پرونده‌ها و ابزارهایی پیدا کنید که به آن‌ها دسترسی دارید."],
    ["کارهای اداری تکراری", "یادداشت‌ها، به‌روزرسانی‌ها و پیگیری‌ها را به اقدام‌هایی تبدیل کنید که تیم‌تان می‌تواند تأیید کند."],
    ["هماهنگی دشوار", "مشخص کنید گام بعدی بر عهدهٔ چه کسی است تا کار میان تیم‌ها پیش برود."],
    ["اولویت‌هایی که از قلم می‌افتند", "موعدها و تصمیم‌های باز را دوباره پیش چشم بیاورید تا از قلم نیفتند."],
    ["نرم‌افزار نامتناسب با کار", "از ابزاری استفاده کنید که با روند واقعی کار تیم هماهنگ باشد."],
  ],
  solutionsTitle: "طراحی و مهندسی متناسب با کار شما",
  solutionsDescription: "با هم نتیجهٔ مورد انتظار را مشخص می‌کنیم. سپس ویتاریش را با ابزارهای فعلی شما هماهنگ می‌کنیم یا، اگر لازم باشد، نرم‌افزاری تخصصی می‌سازیم.",
  solutionsLink: "آشنایی با راهکارهای تخصصی",
  example: "نرم‌افزار تخصصی", darman: "محیط کاری کلینیک‌ها برای هماهنگی ویزیت‌ها و کارهای روزمرهٔ مرتبط با مراقبت از بیماران.",
  darmanLink: "آشنایی با درمان",
  ctaTitle: "از یک روند کاری شروع کنیم",
  ctaDescription: "بگویید امروز کار چطور انجام می‌شود، کجا کند می‌شود و دوست دارید چه نتیجه‌ای بگیرید.",
  emailLead: "از طریق ایمیل هم می‌توانید با تیم وُرن در تماس باشید.",
  pages: {
    home: { label: "خانه", title: "حرف بزنید، کارها پیش می‌روند.", description: "در ویتاریش نسل تازه‌ای از دستیارهای هوشمند برای محیط کار می‌سازیم. کافی است بگویید چه می‌خواهید. دستیار هم‌زمان با صحبت شما جزئیات را بررسی می‌کند و در چارچوب اختیاراتی که به او داده‌اید، کار را پیش می‌برد.", topics: [] },
    platform: { label: "پلتفرم", title: "پلتفرم ویتاریش", description: "با گفت‌وگو، درخواست‌های روزمره را به اقدام‌هایی تبدیل کنید که تیم بتواند بررسی و اجرا کند.", topics: [
      ["با زبان خودتان حرف بزنید", "سؤال، تغییر یا گام بعدی را همان لحظه توضیح دهید. دستیار با استفاده از اطلاعات موجود در محیط کاری، اقدام بعدی را آماده می‌کند."],
      ["اختیار اجرا را حفظ کنید", "دسترسی‌ها طبق مجوزهای موجود تعیین می‌شوند. اگر روند کار به تأیید نیاز داشته باشد، اقدام پیشنهادی را پیش از اجرا بررسی می‌کنید."],
      ["کارهای مرتبط را یک‌جا پیش ببرید", "جست‌وجو، یادداشت‌برداری، وظایف، زمان‌بندی و پیگیری را در روندهای کاری دلخواه کنار هم بیاورید."],
    ] },
    solutions: { label: "راهکارهای تخصصی", title: "راهکار متناسب با کار شما", description: "کمک می‌کنیم مشخص کنید دستیار در کدام بخش می‌تواند بهبود قابل‌اندازه‌گیری ایجاد کند و راهکار را متناسب با همان روند طراحی می‌کنیم.", topics: [
      ["ویتاریش را پیکربندی کنید", "ابزارهای فعلی را وصل می‌کنیم و مشخص می‌کنیم دستیار چه کارهایی انجام دهد، چه کسی بتواند آن‌ها را درخواست کند و کدام اقدام‌ها نیاز به بازبینی دارند."],
      ["نرم‌افزار تخصصی بسازید", "اگر روند کار به صفحه‌ها، داده‌ها یا کنترل‌های اختصاصی نیاز داشته باشد، نرم‌افزار را بر اساس همان نیازها طراحی و پیاده‌سازی می‌کنیم."],
      ["از نتیجه شروع کنید", "یک مورد واقعی را با هم مرور می‌کنیم و پیش از گسترش راهکار، دربارهٔ روند اولیه و شیوهٔ ارزیابی آن به توافق می‌رسیم."],
    ] },
    about: { label: "دربارهٔ ما", title: "وُرن، سازندهٔ ویتاریش", description: "وُرن از سال ۲۰۱۹ نرم‌افزارهای کاربردی متناسب با شیوهٔ کار تیم‌ها می‌سازد.", topics: [] },
    purpose: { label: "هدف ما", title: "نرم‌افزار را با کار هماهنگ کنیم", description: "آدم‌ها باید بتوانند نیازشان را با زبان خودشان بیان کنند و اختیار تصمیم بعدی را در دست داشته باشند.", topics: [
      ["از یک کار واقعی شروع کنیم", "اول می‌فهمیم چه کسانی کار را انجام می‌دهند، به چه ابزارهایی وابسته‌اند و در کدام مرحله کار کند می‌شود."],
      ["مسئولیت را روشن نگه داریم", "دستیار باید تغییرهای پیشنهادی را نشان دهد و مجوزها و تأییدهای مورد اتکای تیم را رعایت کند."],
    ] },
    contact: { label: "تماس", title: "درخواست مشاوره", description: "توضیح دهید کدام بخش از کارتان را می‌خواهید بهتر کنید تا دربارهٔ یک گام عملی با هم صحبت کنیم.", topics: [] },
  },
};

export const publicCopy = { en, fa };
