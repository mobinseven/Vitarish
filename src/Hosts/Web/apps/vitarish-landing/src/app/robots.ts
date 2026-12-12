import type { MetadataRoute } from "next";
import { publicSiteOrigin } from "./publicRoutes";
import { LandingRoutes } from "./routes";

export default function robots(): MetadataRoute.Robots {
  return {
    rules: { userAgent: "*", allow: "/", disallow: [LandingRoutes.PlatformHome, LandingRoutes.Account, LandingRoutes.Handoff, LandingRoutes.SignIn, LandingRoutes.Studio] },
    sitemap: `${publicSiteOrigin}/sitemap.xml`,
  };
}
