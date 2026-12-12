import { NextResponse, type NextRequest } from "next/server";
import { parseLocaleCookie, readLocaleCookieDomain, serializeLocaleCookie } from "@vitarish/localization";
import { formerPublicRoute, isPublicSitePath, publicPathHeader, publicRoute } from "./app/publicRoutes";

export function middleware(request: NextRequest) {
  const requestHeaders = new Headers(request.headers);
  const path = request.nextUrl.pathname;
  const replacement = formerPublicRoute(path);
  if (replacement) {
    const destination = request.nextUrl.clone();
    destination.pathname = replacement;
    return NextResponse.redirect(destination, 308);
  }
  requestHeaders.delete(publicPathHeader);
  if (isPublicSitePath(path)) requestHeaders.set(publicPathHeader, path);
  const response = NextResponse.next({ request: { headers: requestHeaders } });
  const route = publicRoute(path);
  if (route && parseLocaleCookie(request.headers.get("cookie")) !== route.locale) {
    response.headers.append("Set-Cookie", serializeLocaleCookie(route.locale, readLocaleCookieDomain(process.env)));
  }
  return response;
}

export const config = {
  matcher: ["/((?!api/|_next/|.*\\.).*)"],
};
