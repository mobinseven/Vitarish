"use client";

import { Alert, Button, Checkbox, CheckboxGroup, Form, Input, Label, Radio, RadioGroup, Surface, TextArea, TextField } from "@heroui/react";
import { submitContactInquiry } from "@vitarish/communications";
import { useEffect, useRef, useState } from "react";
import { consultationCopy } from "./consultationCopy";

const initial = { company: "", field: "", size: "", example: "", goal: "", detail: "", name: "", phone: "", email: "", via: "" };
const consultationGoal = "Vitarish consultation";

export function Consultation({locale}: {locale: keyof typeof consultationCopy}) {
  const t = consultationCopy[locale];
  const [values, set] = useState(initial);
  const [issues, choose] = useState<string[]>([]);
  const [step, move] = useState(0);
  const [status, report] = useState<"idle"|"invalid"|"busy"|"failed"|"done">("idle");
  const pending = useRef<AbortController | null>(null);
  const title = useRef<HTMLHeadingElement>(null);
  const busy = status === "busy";
  const goal = t.goals.findIndex(g => g === values.goal);
  const last = step === t.steps.length - 1;
  useEffect(() => () => pending.current?.abort(), []);
  function navigate(next: number) {
    report("idle");
    move(next);
    requestAnimationFrame(() => title.current?.focus());
  }
  function field(key: keyof typeof initial, label: string, maxLength: number, optional = false, multiline = false) {
    return <TextField key={key} isRequired={!optional} isDisabled={busy} value={values[key]}
      type={key === "email" ? "email" : key === "phone" ? "tel" : "text"}
      onChange={v => set(prev => ({...prev, [key]:v}))}>
      <Label>{label}</Label>
      {multiline ? <TextArea rows={4} maxLength={maxLength}/> : <Input dir="auto" maxLength={maxLength}/>}
    </TextField>;
  }
  function options(key: "size"|"goal"|"via", label: string, items: readonly string[]) {
    return <RadioGroup key={key} isDisabled={busy} aria-label={label} value={values[key]} onChange={value => set(prev => ({
      ...prev, [key]:value, detail:key === "goal" && value !== prev.goal ? "" : prev.detail,
    }))}>
      <Label>{label}</Label>
      {items.map(item => <Radio key={item} value={item}><Radio.Content><Radio.Control><Radio.Indicator/></Radio.Control>{item}</Radio.Content></Radio>)}
    </RadioGroup>;
  }
  const lines = [
    [t.company, values.company], [t.field, values.field], [t.size, values.size],
    [t.challenge, issues.join(" / ")], [t.example, values.example], [t.steps[2], values.goal], [t.prompts[goal], values.detail],
  ].filter(([,v]) => v.trim());
  async function advance() {
    if (pending.current) return;
    const valid = [values.field.trim() && values.size, issues.length && values.example.trim(), goal >= 0 && values.detail.trim(),
      values.name.trim() && values.email.trim() && (values.via !== t.methods[1] || values.phone.trim())];
    if (!valid[step]) return report("invalid");
    if (!last) return navigate(step+1);
    const controller = new AbortController();
    pending.current = controller;
    report("busy");
    try {
      const message = [...lines, [t.phone,values.phone], [t.via,values.via]].filter(([,v])=>v.trim()).map(pair=>pair.join("\n")).join("\n\n");
      await submitContactInquiry({name:values.name.trim(), email:values.email.trim(), message, goal:consultationGoal, need:values.goal}, {signal:controller.signal});
      if (!controller.signal.aborted) { set(initial); choose([]); report("done"); }
    } catch {
      if (!controller.signal.aborted) report("failed");
    } finally { pending.current = null; }
  }
  return <Surface className="mx-auto w-full max-w-2xl rounded-3xl p-6 sm:p-10">
    {status === "done" ? <Alert status="success" role="status"><Alert.Content><Alert.Title>{t.done}</Alert.Title></Alert.Content></Alert> :
      <Form className="flex flex-col gap-6" onSubmit={event => {event.preventDefault(); void advance();}}>
        <h2 tabIndex={-1} ref={title} className="scroll-mt-24 text-2xl font-semibold">{(step+1).toLocaleString(locale)} / {t.steps.length.toLocaleString(locale)} · {t.steps[step]}</h2>
        <p>{t.privacy}</p>
        {step === 0 && <>{field("company",t.company,100,true)}{field("field",t.field,150)}{options("size",t.size,t.sizes)}</>}
        {step === 1 && <>
          <CheckboxGroup value={issues} onChange={choose} aria-label={t.challenge}>
            <Label>{t.challenge}</Label>
            {t.issues.map(issue => <Checkbox key={issue} value={issue}><Checkbox.Content><Checkbox.Control><Checkbox.Indicator/></Checkbox.Control>{issue}</Checkbox.Content></Checkbox>)}
          </CheckboxGroup>
          {field("example",t.example,450,false,true)}
        </>}
        {step === 2 && <>{options("goal", t.steps[2],t.goals)}{goal >= 0 && field("detail",t.prompts[goal],450,false,true)}</>}
        {last && <>
          <h3 className="font-semibold">{t.review}</h3>
          <dl className="grid gap-3 wrap-anywhere">{lines.map(([k,v]) => <div key={k}><dt className="font-medium">{k}</dt><dd dir="auto">{v}</dd></div>)}</dl>
          {field("name",t.name,120)}{field("email",t.email,254)}{field("phone",t.phone,32,true)}{options("via",t.via,t.methods)}
        </>}
        {(status === "invalid" || status === "failed") && <Alert status="danger" role="alert"><Alert.Content><Alert.Title>{t[status]}</Alert.Title></Alert.Content></Alert>}
        <div className="flex flex-wrap justify-between gap-3">
          {step > 0 && <Button type="button" variant="secondary" isDisabled={busy} onPress={() => navigate(step-1)}>{t.back}</Button>}
          <Button type="submit" isDisabled={busy}>{busy ? t.busy : last ? t.send : t.next}</Button>
        </div>
      </Form>}
  </Surface>;
}
