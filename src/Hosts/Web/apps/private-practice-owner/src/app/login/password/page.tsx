"use client";

import { useSearchParams } from "next/navigation";
import { useSignInNavigation } from "../LoginFrame";
import { LoginForm, LoginPageCard } from "@vitarish/auth";
import { useLocalizedText } from "@/localization";
import { Routes } from "@/app/routes";

export default function PasswordLoginPage() {
  const { t } = useLocalizedText();
  const searchParams = useSearchParams();
  const navigate = useSignInNavigation();

  return (
    <LoginPageCard
      returnUrlSearchParams={searchParams}
      title={t("auth.login.shortTitle")}
      subtitle={t("auth.login.credentialsSubtitle")}
      skeletonHeight="184px"
      backHref={Routes.Login.Index}
    >
      <LoginForm navigate={navigate} returnUrlSearchParams={searchParams} forgotPasswordHref={Routes.Login.ForgotPassword} />
    </LoginPageCard>
  );
}
