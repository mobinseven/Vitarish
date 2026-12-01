"use client";

import { useSearchParams } from "next/navigation";
import { useSignInNavigation } from "../LoginFrame";
import { LoginPageCard, PhoneOtpForm } from "@vitarish/auth";
import { useLocalizedText } from "@/localization";
import { Routes } from "@/app/routes";

export default function PhoneLoginPage() {
  const { t } = useLocalizedText();
  const searchParams = useSearchParams();
  const navigate = useSignInNavigation();

  return (
    <LoginPageCard
      returnUrlSearchParams={searchParams}
      title={t("auth.otp.phoneTitle")}
      subtitle={t("auth.otp.phoneSubtitle")}
      skeletonHeight="112px"
      backHref={Routes.Login.Index}
    >
      <PhoneOtpForm navigate={navigate} returnUrlSearchParams={searchParams} />
    </LoginPageCard>
  );
}
