type Topic = readonly [title: string, description: string];

const en = {
  navigation: "Main navigation", closeMenu: "Close navigation", footerNavigation: "Explore Vitarish", theme: "Switch color theme",
  signIn: "Sign in", consult: "Request a consultation", explore: "Explore the platform",
  footerDescription: "Vitarish designs and develops business software and voice assistants for professional use.",
  problemsTitle: "Where Vitarish saves time",
  problems: [
    ["Entering the same details twice", "Say it once. Review the completed fields."],
    ["Searching across records", "Ask one question and see the relevant entries."],
    ["Follow-ups without an owner", "See who needs to act and by when."],
  ] satisfies Topic[],
  solutionsTitle: "Built around your team",
  solutionsDescription: "We configure Vitarish for your workflow or build a specialized application on it.",
  solutionsLink: "Explore specialized solutions",
  example: "Specialized application", darman: "Appointments, patient records and care coordination in one workspace.",
  darmanLink: "Explore DARMAN",
  ctaTitle: "What takes up too much of your day?",
  ctaDescription: "Bring one example to a conversation with our engineers.",
  emailLead: "Write to us at",
  pages: {
    home: { label: "Home", title: "Speak naturally. Get work done.", description: "Ask Vitarish to find a record, move an appointment or draft a reply.", topics: [] },
    platform: { label: "Platform", title: "How Vitarish works", description: "Speak to your assistant while you work. It can check records and schedules as you talk.", topics: [
      ["Ask about a record", "Ask what you promised a customer last week. The assistant can show you the answer alongside the original note."],
      ["Access stays with you", "The assistant can only look up records you have permission to see."],
      ["Review before sending", "When a message needs your approval, you can read and edit the draft before it goes out."],
    ] },
    solutions: { label: "Specialized solutions", title: "Software for your business", description: "We look at how you work, then decide with you what to configure in Vitarish and what to build from scratch.", topics: [
      ["Configuration", "We set up who can see each record, how work moves between colleagues and when approval is required."],
      ["Custom development", "We build the forms, reports and tools your staff need on the Vitarish platform."],
      ["Testing with staff", "Before launch, the people who will use the software try it with examples from a typical working day."],
    ] },
    about: { label: "About", title: "About Vitarish", description: "Our engineers build business applications and the voice assistants that work with them.", topics: [] },
    purpose: { label: "Purpose", title: "Make software fit the work", description: "People should be able to describe what they need in their own words and stay in control of what happens next.", topics: [
      ["Start with a real task", "We start by understanding the people doing the work, the tools they depend on, and where the process slows them down."],
      ["Keep responsibility clear", "An assistant should make proposed changes visible and respect the permissions and approvals the team relies on."],
    ] },
    contact: { label: "Contact", title: "Request a consultation", description: "Tell us about a recurring problem at work and how to reach you.", topics: [] },
  },
};

const fa: typeof en = {
  navigation: "ناوبری اصلی", closeMenu: "بستن ناوبری", footerNavigation: "بخش‌های ویتاریش", theme: "تغییر حالت نمایش",
  signIn: "ورود", consult: "درخواست مشاوره", explore: "آشنایی با ویتاریش",
  footerDescription: "ویتاریش در زمینهٔ طراحی و ساخت نرم‌افزارهای سازمانی و دستیارهای صوتی هوشمند فعالیت می‌کند.",
  problemsTitle: "ویتاریش کجا به کارتان می‌آید؟",
  problems: [
    ["ثبت چندبارهٔ اطلاعات", "یک بار بگویید تا دستیار برگه‌ها را پُر کند."],
    ["جست‌وجو در چند پرونده", "بپرسید تا دستیار سوابق مربوط را یک‌جا نشان دهد."],
    ["کارهای بی‌پیگیری", "برای هر کار، نام مسئول و مهلت انجام را ببینید."],
  ],
  solutionsTitle: "نرم‌افزار ویژهٔ کار شما",
  solutionsDescription: "گاهی با چند تغییر در ویتاریش به نتیجه می‌رسید. اگر نیازتان فراتر باشد، برنامه‌ای ویژهٔ شما می‌سازیم.",
  solutionsLink: "آشنایی با راهکارهای تخصصی",
  example: "نرم‌افزار تخصصی", darman: "برای نوبت‌دهی و نگهداری پروندهٔ بیماران در مطب و درمانگاه.",
  darmanLink: "آشنایی با درمان",
  ctaTitle: "کدام کار بیش از اندازه وقتتان را می‌گیرد؟",
  ctaDescription: "یک نمونه را با مهندسان ویتاریش بررسی کنید.",
  emailLead: "نشانی رایانامهٔ ما",
  pages: {
    home: { label: "خانه", title: "حرف بزنید، کارها پیش می‌روند.", description: "از ویتاریش بخواهید پرونده‌ای را پیدا کند، نوبتی را جابه‌جا کند یا پاسخی بنویسد.", topics: [] },
    platform: { label: "سامانه", title: "ویتاریش چگونه کار می‌کند؟", description: "خواسته‌تان را به زبان خودتان بگویید. دستیار صوتی ویتاریش همان لحظه به سراغ پرونده‌ها و برنامهٔ کاری شما می‌رود.", topics: [
      ["گفت‌وگو", "می‌توانید وسط کار بپرسید «آخرین بار چه قولی به این مشتری دادیم؟» و پاسخ را کنار یادداشت همان روز ببینید."],
      ["دسترسی", "دستیار تنها به بخش‌هایی سر می‌زند که شما اجازهٔ دیدنشان را دارید."],
      ["بازبینی", "اگر فرستادن پیام به تأیید شما نیاز داشته باشد، پیش‌نویس را می‌بینید و می‌توانید پیش از فرستادن آن را ویرایش کنید."],
    ] },
    solutions: { label: "راهکارهای تخصصی", title: "نرم‌افزار برای کار شما", description: "روش کارتان را با هم بررسی می‌کنیم تا روشن شود کجا می‌توان از امکانات ویتاریش بهره گرفت و چه چیزی را باید از نو ساخت.", topics: [
      ["تنظیم سامانه", "دسترسی همکاران، ترتیب انجام کارها و جاهایی را که نیاز به تأیید دارند مشخص می‌کنیم."],
      ["ساخت برنامه", "اگر کارتان به برگه‌ها، گزارش‌ها یا ابزارهای ویژه نیاز دارد، آن‌ها را بر پایهٔ ویتاریش می‌سازیم."],
      ["آزمودن راهکار", "پیش از راه‌اندازی، چند نمونه از کارهای روزانه را همراه کسانی که با برنامه کار می‌کنند می‌آزماییم."],
    ] },
    about: { label: "دربارهٔ ما", title: "دربارهٔ ویتاریش", description: "در ویتاریش برای کسب‌وکارها نرم‌افزار می‌سازیم و دستیارهای صوتی را به این نرم‌افزارها پیوند می‌دهیم.", topics: [] },
    purpose: { label: "هدف ما", title: "نرم‌افزار را با کار هماهنگ کنیم", description: "برای پاسخ به یک پرسش ساده نباید میان چندین صفحه و پرونده سرگردان شوید.", topics: [
      ["از یک کار واقعی شروع کنیم", "کنار همکارانتان می‌نشینیم و می‌بینیم کدام بخش از کار وقتشان را می‌گیرد."],
      ["تصمیم با شماست", "باید بتوانید ببینید دستیار چه چیزی را تغییر می‌دهد و هر جا لازم است جلوی آن را بگیرید."],
    ] },
    contact: { label: "تماس", title: "درخواست مشاوره", description: "از دشواری‌های کارتان برای ما بنویسید و راهی برای تماس با خودتان بگذارید.", topics: [] },
  },
};

export const publicCopy = { en, fa };
