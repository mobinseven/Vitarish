import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { CentralAuthenticationContinue } from "../../components/CentralAuthentication";
import { AuthenticationSearchParams, AuthenticationWebRoutes } from "../../routes";

const complete = vi.hoisted(() => vi.fn());
vi.mock("../../api/generated/authentication/authentication", () => ({ authenticationContinuationComplete: complete }));
vi.mock("@vitarish/ui/navigation", () => ({
  carryNavigationTransition: (href: string) => href,
  takeNavigationTransition: vi.fn(),
  isCurrentNavigationTransition: () => true,
  navigationTransitionSignal: vi.fn(),
  useNavigationTransitionParticipant: () => true,
}));
vi.mock("@vitarish/localization", () => ({ useLocalizedText: () => ({ t: (key: string) => key }) }));
vi.mock("../../components/AuthenticationEntryFailure", () => ({ AuthenticationEntryFailure: () => <div role="alert" /> }));

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  complete.mockReset();
});

const app = "https://app.example.test";
const signIn = app + AuthenticationWebRoutes.SignIn;
function renderCompletion(returnUrl: string) {
  const replace = vi.fn();
  const location = new URL(AuthenticationWebRoutes.Continue, "https://auth.example.test");
  location.searchParams.set(AuthenticationSearchParams.Request, "opaque");
  vi.stubGlobal("location", Object.assign(location, { replace }));
  complete.mockResolvedValue({ returnUrl });
  render(<CentralAuthenticationContinue />);
  return replace;
}

it("restarts at the registered app login without replaying the old request", async () => {
  const replace = renderCompletion(signIn);
  await waitFor(() => expect(replace).toHaveBeenCalledWith(signIn));
  expect(complete).toHaveBeenCalledTimes(1);
});

it.each([
  signIn + "?unexpected=1",
  signIn + "#unexpected",
  signIn.replace("https:", "http:"),
  signIn.replace("app.", "user@app."),
  app + AuthenticationWebRoutes.Account,
])("refuses an unsafe app restart %s", async destination => {
  const replace = renderCompletion(destination);
  await screen.findByRole("alert");
  expect(replace).not.toHaveBeenCalled();
});
