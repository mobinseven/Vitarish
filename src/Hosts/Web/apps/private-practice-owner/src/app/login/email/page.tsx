"use client";

import { useSearchParams } from "next/navigation";
import { useSignInNavigation } from "../LoginFrame";
import { EmailOtpForm, LoginPageCard } from "@vitarish/auth";
import { useLocalizedText } from "@/localization";
import { Routes } from "@/app/routes";

export default function EmailLoginPage() {
  const { t } = useLocalizedText();
  const searchParams = useSearchParams();
  const navigate = useSignInNavigation();

  return (
    <LoginPageCard
      returnUrlSearchParams={searchParams}
      title={t("auth.otp.emailTitle")}
      subtitle={t("auth.otp.emailSubtitle")}
      skeletonHeight="112px"
      backHref={Routes.Login.Index}
    >
      <EmailOtpForm navigate={navigate} returnUrlSearchParams={searchParams} />
    </LoginPageCard>
  );
}
