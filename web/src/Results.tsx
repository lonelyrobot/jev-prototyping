import type { ClassifiedItem, KeyProbability } from './api'
import { sectionStyle } from './sections'

const percent = (value: number) => `${Math.round(value * 100)}%`

function Bars({ label, rows, accent }: { label: string; rows: KeyProbability[]; accent: (key: string) => string }) {
  return (
    <>
      <h3>{label}</h3>
      {/* The API sorts these highest first. */}
      <ul className="bars" aria-label={label}>
        {rows.map((row) => (
          <li key={row.key}>
            <span className="bar-label">{row.label}</span>
            <span className="bar-track">
              <span className="bar-fill" style={{ width: percent(row.probability), background: accent(row.key) }} />
            </span>
            <span className="bar-value">{percent(row.probability)}</span>
          </li>
        ))}
      </ul>
    </>
  )
}

export default function Results({ result }: { result: ClassifiedItem }) {
  const { section, item } = result
  const style = sectionStyle(section.key)

  return (
    <section className="results" aria-label="Results">
      <div className="closest">
        <span className="badge" style={{ borderColor: style.accent }} aria-hidden="true">
          {style.icon}
        </span>
        <div>
          <h2>{item.label}</h2>
          <p className="section-name">{section.label}</p>
          <p>
            {percent(item.confidence)} item, {percent(section.confidence)} section confidence
          </p>
        </div>
      </div>

      <Bars label={`Item types in ${section.label}`} rows={item.probabilities} accent={() => style.accent} />
      <Bars label="Sections" rows={section.probabilities} accent={(key) => sectionStyle(key).accent} />
    </section>
  )
}
