import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, it } from "vitest";
import { ApiError } from "@vitarish/api-client";
import { LocalizationProvider } from "@vitarish/localization";
import { AuthenticationEntryFailure } from "../../components/AuthenticationEntryFailure";
import { authMessageCatalogs } from "../../localization/catalogs";
import { AuthenticationWebRoutes } from "../../routes";

afterEach(cleanup);

it.each(["fa", "en"] as const)("shows a localized failure and recovery link in %s for blank API errors", locale => {
  const messages = authMessageCatalogs[locale];
  for (const title of ["", "   "]) {
    const { unmount } = render(
      <LocalizationProvider locale={locale} messages={messages}>
        <AuthenticationEntryFailure error={new ApiError({ status: 502, title })} />
      </LocalizationProvider>,
    );
    expect(screen.getByRole("alert")).toHaveTextContent(messages.auth.failures.providerFailure);
    expect(screen.getByRole("link")).toHaveAttribute("href", AuthenticationWebRoutes.SignIn);
    unmount();
  }
});
