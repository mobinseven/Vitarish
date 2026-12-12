"use client";

import { Button, Card } from "@heroui/react";
import { useState } from "react";
import { scenarios } from "./scenarios";
import styles from "./voice.module.css";

export function VoiceDemo({ locale }: { locale: keyof typeof scenarios }) {
  const t = scenarios[locale];
  const [index, setIndex] = useState(0);
  const count = t.examples.length;
  const [, request, steps, response] = t.examples[index];
  function select(i: number) {
    setIndex((i + count) % count);
  }
  return <section id="voice" data-theme="dark" aria-labelledby="voice-title" className={`dark ${styles.band}`}>
    <div className={styles.inner}>
      <h2 id="voice-title">{t.title}</h2>
      <p>{t.intro}</p>
      <div>
        <div className={styles.row}>
          {t.examples.map(([name], i) => <Button key={name} size="sm" variant={i === index ? "primary" : "secondary"}
            aria-pressed={i === index} onPress={() => select(i)}>{name}</Button>)}
        </div>
        <div key={index} className={styles.scene} aria-live="polite">
          <div className={styles.quote}><i className="fa-regular fa-microphone" aria-hidden="true" />
            <span className="sr-only">{t.request}</span> {request}</div>
          <div className={styles.nodes}>{steps.map((step,i) => <Card key={step} className={styles.node}>
            <i aria-hidden="true" className={["fa-regular fa-folder-open","fa-regular fa-code-branch","fa-regular fa-list-check"][i]} />
            {step}</Card>)}</div>
          <div className={styles.answer}><span className="sr-only">{t.result}</span><p>{response}</p></div>
        </div>
        <div className={styles.row}>
          <Button isIconOnly variant="ghost" aria-label={t.before} onPress={() => select(index-1)}><i aria-hidden="true" className="fa-solid fa-chevron-left rtl:rotate-180" /></Button>
          <Button isIconOnly variant="ghost" aria-label={t.after} onPress={() => select(index+1)}><i aria-hidden="true" className="fa-solid fa-chevron-right rtl:rotate-180" /></Button>
        </div>
      </div>
      <details><summary>{t.all}</summary>
        {t.examples.map(([name, q, nodes, a]) => <div key={name}><h3>{name}</h3><p>{q}</p><p>{nodes.join(" · ")}</p><p>{a}</p></div>)}
      </details>
    </div>
  </section>;
}
