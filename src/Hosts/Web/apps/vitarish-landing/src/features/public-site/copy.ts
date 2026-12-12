import type { PublicPage } from "../../app/publicRoutes";
import type { SupportedLocale } from "@vitarish/localization";

type Topic = readonly [title: string, description: string];
type PageCopy = { label: string; title: string; description: string; topics: readonly Topic[] };
type PublicCopy = {
  pages: Record<PublicPage, PageCopy>;
  navigation: string;
  faq: string;
  allCapabilities: string;
  questions: readonly Topic[];
  example: string;
  signIn: string;
  theme: string;
  emailLead: string;
  darman: string;
  darmanLink: string;
  contactLead: string;
};

export const publicCopy: Record<SupportedLocale, PublicCopy> = {
  en: {
    navigation: "Main navigation",
    faq: "Frequently asked questions",
    allCapabilities: "View all platform capabilities",
    example: "Available app",
    darman: "Private-practice management for appointments, patient records and care teams.",
    darmanLink: "Visit DARMAN",
    signIn: "Sign in",
    theme: "Toggle light or dark mode",
    emailLead: "For inquiries about Vitarish, email the VORN team.",
    contactLead: "Message Vitarish on WhatsApp for general questions about the platform.",
    pages: {
      home: {
        label: "Home",
        title: "Vitarish, a platform for business operations",
        description: "Vitarish is a software platform for running day-to-day operations. We build apps for specific kinds of work on a shared foundation for scheduling, communications, requests and documents.",
        topics: [],
      },
      platform: {
        label: "Platform",
        title: "How the Vitarish platform works",
        description: "A Vitarish account gives each person a way to sign in, manage their account and open the workspaces they belong to. Apps provide the tools teams use inside those workspaces.",
        topics: [
          ["One account per person", "Sign in through Vitarish and manage your personal account independently of any workplace. Use your own account when you join a team."],
          ["Workspaces for teams", "A workspace belongs to a team or business in an app. People with access to more than one workspace can choose where to work from their platform home."],
          ["Apps for specific work", "An app defines the tools available in its workspaces. In a private practice, a coordinator can set up services and staff shifts, book a patient into a time slot, and use the patient record to continue the next step of care."],
        ],
      },
      capabilities: {
        label: "Capabilities",
        title: "What Vitarish supports",
        description: "These are building blocks we use to develop Vitarish apps. Each app makes a specific set of tools available for the work it supports.",
        topics: [
          ["Scheduling", "Define services and shifts, manage bookable time slots, and track reservations as they change."],
          ["Communications", "Use configured channels such as SMS or email for messages and notifications, including appointment reminders."],
          ["Requests and workflows", "Record requests and track their status, so the team can see which items still need attention."],
          ["AI-assisted work", "In app experiences that support it, people can ask questions in natural language and review the answers before using them."],
          ["Knowledge and search", "Organize knowledge sources and search indexed material to find information relevant to a task."],
          ["Files and documents", "Store files and give people access through the app workflows where they need them."],
          ["Commerce", "Commerce components provide reusable structures for offerings and orders in apps that need them."],
          ["Central sign-in and account settings", "Sign in with a Vitarish account. The personal account area is where you manage your own profile and sign-in settings."],
          ["Workspace access", "Open a workspace from your platform home. Access depends on your membership in that workspace and the permissions your role gives you."],
          ["Workspace setup", "When an app supports self-service setup, follow its setup steps to create a workspace for your team. You can have a Vitarish account before you create or join a workspace."],
        ],
      },
      about: {
        label: "About",
        title: "About Vitarish",
        description: "Vitarish builds software around the work people need to do. Our purpose is to make everyday operations easier to manage so teams have more time for the work they care about.",
        topics: [
          ["Start with the daily work", "We start with how teams actually work: who does what, what information they need, and where handoffs happen."],
          ["Give people a clear starting point", "The platform gives people one place to reach their workspaces. Each app organizes its tools around the work of the team that uses it."],
        ],
      },
      contact: {
        label: "Contact",
        title: "Contact Vitarish",
        description: "Find the right place for questions about Vitarish, your account or the app you use.",
        topics: [
          ["Your Vitarish account", "To manage your personal profile or sign-in settings, open your Vitarish account."],
          ["Questions about the clinic app", "Visit DARMAN for information about the private-practice app and how to get started."],
        ],
      },
    },
    questions: [
      ["What can teams do with Vitarish apps?", "Apps combine tools for the work a team does. Shared building blocks include scheduling, communications, requests, knowledge and search, documents, commerce and AI-assisted work."],
      ["How do scheduling and communications fit together?", "An app can use scheduling tools to organize services, shifts and reservations and use a configured channel to send a reminder about a booking."],
      ["Are the same capabilities available in every app?", "Each app combines the tools its users need. The capabilities page describes the building blocks we use to develop apps."],
    ],
  },
  fa: {
    navigation: "منوی اصلی",
    faq: "پرسش‌های متداول",
    allCapabilities: "همهٔ امکانات پلتفرم را ببینید",
    example: "برنامهٔ فعال",
    darman: "برنامهٔ مدیریت مطب برای نوبت‌دهی، پروندهٔ بیماران و هماهنگی تیم درمان.",
    darmanLink: "وب‌سایت درمان (DARMAN)",
    signIn: "ورود",
    theme: "تغییر حالت روشن یا تیره",
    emailLead: "برای پرسش‌های مربوط به ویتاریش، به تیم وُرن ایمیل بزنید.",
    contactLead: "برای پرسش‌های عمومی دربارهٔ پلتفرم ویتاریش در واتس‌اپ پیام بفرستید.",
    pages: {
      home: {
        label: "خانه",
        title: "ویتاریش، پلتفرمی برای ادارهٔ کسب‌وکار",
        description: "ویتاریش پلتفرمی نرم‌افزاری برای ادارهٔ کارهای روزمره است. برای نیازهای مشخص هر کسب‌وکار برنامه می‌سازیم و از امکانات مشترکی مانند زمان‌بندی، پیام‌رسانی، پیگیری درخواست‌ها و مدیریت اسناد استفاده می‌کنیم.",
        topics: [],
      },
      platform: {
        label: "پلتفرم",
        title: "پلتفرم ویتاریش چگونه کار می‌کند؟",
        description: "با حساب ویتاریش وارد می‌شوید، حساب شخصی‌تان را مدیریت می‌کنید و به فضاهای کاری خود دسترسی پیدا می‌کنید. هر برنامه ابزارهای مورد نیاز تیم را در همان فضای کاری ارائه می‌کند.",
        topics: [
          ["یک حساب برای هر نفر", "از طریق ویتاریش وارد شوید و حساب شخصی خود را جدا از محیط کارتان مدیریت کنید. برای پیوستن به تیم از حساب خودتان استفاده کنید."],
          ["فضای کاری برای تیم‌ها", "فضای کاری متعلق به یک تیم یا کسب‌وکار در یک برنامه است. اگر به چند فضای کاری دسترسی دارید، می‌توانید از صفحهٔ خانهٔ ویتاریش فضای مورد نظرتان را باز کنید."],
          ["برنامه‌های متناسب با کار", "هر برنامه ابزارهای متناسب با کار تیم را ارائه می‌کند. برای نمونه، مسئول پذیرش مطب می‌تواند خدمات و شیفت‌های کارکنان را تنظیم کند، برای بیمار نوبت بگیرد و برای ادامهٔ روند درمان به پروندهٔ او مراجعه کند."],
        ],
      },
      capabilities: {
        label: "امکانات",
        title: "امکانات ویتاریش",
        description: "این امکانات اجزای مشترکی هستند که در ساخت برنامه‌های ویتاریش به کار می‌بریم. امکاناتی که در اختیار هر تیم قرار می‌گیرد به برنامه و نوع کار آن تیم بستگی دارد.",
        topics: [
          ["زمان‌بندی و نوبت‌دهی", "خدمات و شیفت‌ها را تعریف کنید، زمان‌های قابل رزرو را مدیریت کنید و تغییرات نوبت‌ها را پیگیری کنید."],
          ["ارتباطات", "برای ارسال پیام و اعلان، از جمله یادآوری نوبت، از کانال‌های تنظیم‌شده مانند پیامک یا ایمیل استفاده کنید."],
          ["درخواست‌ها و گردش کار", "درخواست‌ها را ثبت و وضعیت آن‌ها را پیگیری کنید تا مشخص باشد کدام موارد هنوز به رسیدگی نیاز دارند."],
          ["دستیار هوش مصنوعی", "در بخش‌هایی که این امکان را دارند، می‌توان با زبان طبیعی پرسش کرد و پاسخ را پیش از استفاده بررسی کرد."],
          ["دانش و جست‌وجو", "منابع دانش را سازمان‌دهی کنید و در مطالب نمایه‌شده بگردید تا اطلاعات مرتبط با کارتان را پیدا کنید."],
          ["فایل‌ها و اسناد", "فایل‌ها را نگه دارید و دسترسی به آن‌ها را در بخش‌هایی فراهم کنید که افراد به این فایل‌ها نیاز دارند."],
          ["تجارت", "امکانات مشترک تجارت برای برنامه‌هایی که به تعریف اقلام قابل عرضه و ثبت سفارش نیاز دارند، ساختار آماده فراهم می‌کند."],
          ["ورود یکپارچه و تنظیمات حساب", "با حساب ویتاریش وارد شوید. در بخش حساب شخصی می‌توانید مشخصات خود و تنظیمات ورود را مدیریت کنید."],
          ["دسترسی به فضای کاری", "فضای کاری را از خانهٔ ویتاریش باز کنید. دسترسی شما به عضویت در آن فضا و مجوزهای نقشتان بستگی دارد."],
          ["راه‌اندازی فضای کاری", "در برنامه‌هایی که امکان راه‌اندازی مستقیم دارند، می‌توانید مراحل ایجاد فضای کاری تیم‌تان را طی کنید. پیش از ساختن یا پیوستن به یک فضای کاری هم می‌توانید حساب ویتاریش داشته باشید."],
        ],
      },
      about: {
        label: "دربارهٔ ما",
        title: "دربارهٔ ویتاریش",
        description: "ویتاریش نرم‌افزارهایی می‌سازد که با نیازهای واقعی کار هماهنگ باشند. هدف ما ساده‌تر کردن ادارهٔ کارهای روزمره است تا تیم‌ها وقت بیشتری برای کارهای مهم خود داشته باشند.",
        topics: [
          ["از کار روزمره شروع می‌کنیم", "بررسی می‌کنیم هر نفر چه کاری انجام می‌دهد، به چه اطلاعاتی نیاز دارد و کار در کدام مرحله از یک نفر به نفر دیگر سپرده می‌شود."],
          ["یک نقطهٔ شروع روشن", "ویتاریش دسترسی به فضاهای کاری را از یک جا ممکن می‌کند. ابزارهای هر برنامه متناسب با کار تیمی چیده می‌شوند که از آن استفاده می‌کند."],
        ],
      },
      contact: {
        label: "تماس",
        title: "تماس با ویتاریش",
        description: "برای پرسش‌های مربوط به ویتاریش، حساب کاربری یا برنامه‌ای که استفاده می‌کنید، از راه‌های زیر اقدام کنید.",
        topics: [
          ["حساب ویتاریش", "برای مدیریت مشخصات شخصی یا تنظیمات ورود، به بخش حساب ویتاریش بروید."],
          ["پرسش دربارهٔ برنامهٔ مطب", "برای آشنایی با برنامهٔ مدیریت مطب و نحوهٔ شروع کار، به وب‌سایت درمان سر بزنید."],
        ],
      },
    },
    questions: [
      ["با برنامه‌های ویتاریش چه کارهایی می‌توان انجام داد؟", "هر برنامه ابزارهای لازم برای کار یک تیم را کنار هم می‌گذارد. امکانات مشترک شامل زمان‌بندی، ارتباطات، پیگیری درخواست‌ها، جست‌وجو در منابع دانش، اسناد، تجارت و دستیار هوش مصنوعی است."],
      ["زمان‌بندی و ارتباطات چگونه در کنار هم به کار می‌روند؟", "یک برنامه می‌تواند خدمات، شیفت‌ها و نوبت‌ها را با ابزار زمان‌بندی مدیریت کند و از راه ارتباطی تنظیم‌شده برای یادآوری نوبت استفاده کند."],
      ["آیا همهٔ برنامه‌ها امکانات یکسانی دارند؟", "هر برنامه ابزارهای مورد نیاز کاربرانش را ارائه می‌کند. در صفحهٔ امکانات، اجزای مشترکی را معرفی کرده‌ایم که در ساخت برنامه‌ها به کار می‌بریم."],
    ],
  },
};
