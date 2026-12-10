"use client";

import React, { useState, useEffect, useCallback } from "react";
import {
  Lightbulb,
  Plus,
  CheckCircle2,
  Sliders,
  Sparkles,
  Layers,
  FlaskConical,
  RefreshCw
} from "lucide-react";
import Link from "next/link";
import { LoadingSkeleton, ErrorBanner, EmptyState } from "@/components/ui/StateFeedback";
import { StrategiesApi, isMockEnabled, MOCK_STRATEGIES } from "@/lib/api";
import { StrategyDto, StrategyRuleDto } from "@/types";

const OPERATOR_LABELS: Record<string, string> = {
  GreaterThan: ">",
  LessThan: "<",
  GreaterThanOrEqual: "≥",
  LessThanOrEqual: "≤",
  Equal: "=",
  CrossAbove: "yukarı keser",
  CrossBelow: "aşağı keser",
  Between: "arasında"
};

function describeRule(rule: StrategyRuleDto): string {
  const op = OPERATOR_LABELS[rule.operator] ?? rule.operator;
  if (rule.operator === "Between") {
    return `${rule.indicator} ${rule.value ?? "?"} ile ${rule.secondaryValue ?? "?"} ${op}`;
  }
  const target = rule.comparisonIndicator ?? (rule.value !== null && rule.value !== undefined ? String(Number(rule.value)) : "?");
  return `${rule.indicator} ${op} ${target}`;
}

// Mirrors ScoringEngine on the server: total = trend + momentum + volume + structure, clamped to 0-100.
const SHARED_SCORING_MODEL = [
  { title: "Trend", max: 40, detail: "Fiyat > EMA20, EMA20 > EMA50, EMA50 > EMA200, SuperTrend AL, ADX ≥ 20" },
  { title: "Momentum", max: 30, detail: "RSI 50-65 bandı, MACD > sinyal, genişleyen MACD histogramı, Stokastik AL" },
  { title: "Hacim", max: 15, detail: "Hacim / 20 günlük ortalama oranı ve OBV" },
  { title: "Fiyat yapısı", max: 15, detail: "Direnç kırılımı, daha yüksek tepe, daha yüksek dip" }
];


export default function StrategiesPage() {
  const [strategies, setStrategies] = useState<StrategyDto[]>([]);
  const [selectedStrategy, setSelectedStrategy] = useState<StrategyDto | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);

  const [showModal, setShowModal] = useState(false);
  const [newStrategyName, setNewStrategyName] = useState("");
  const [newStrategyDesc, setNewStrategyDesc] = useState("");
  const [ruleIndicator, setRuleIndicator] = useState("RSI14");
  const [ruleOperator, setRuleOperator] = useState("GreaterThan");
  const [ruleValue, setRuleValue] = useState(50);
  const [submitting, setSubmitting] = useState(false);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await StrategiesApi.getStrategies();
      setStrategies(data);
      if (data.length > 0) {
        setSelectedStrategy(data[0]);
      }
    } catch (err: any) {
      if (isMockEnabled()) {
        setStrategies(MOCK_STRATEGIES);
        setSelectedStrategy(MOCK_STRATEGIES[0]);
      } else {
        setError(err.message || "Stratejiler yüklenirken hata oluştu.");
      }
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadData();
  }, [loadData]);

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newStrategyName.trim()) return;

    setSubmitting(true);
    try {
      const created = await StrategiesApi.createStrategy({
        name: newStrategyName.trim(),
        description: newStrategyDesc.trim() || "Kullanıcı tanımlı özel kantitatif kural seti.",
        strategyType: "Technical",
        timeframe: 250,
        rules: [{ indicator: ruleIndicator, operator: ruleOperator, value: ruleValue, weight: 100, ruleGroup: "Entry", isRequired: true }]
      });
      setStrategies(prev => [...prev, created]);
      setSelectedStrategy(created);
      setShowModal(false);
      setNewStrategyName("");
      setNewStrategyDesc("");
    } catch (err: any) {
      if (isMockEnabled()) {
        const mockCreated: StrategyDto = {
          id: strategies.length + 1,
          name: newStrategyName.trim(),
          description: newStrategyDesc.trim() || "Özel kural seti",
          strategyType: "Technical",
          timeframe: "Daily",
          targetTimeframe: "Daily",
          isActive: true,
          rulesCount: 3,
          rules: []
        };
        setStrategies(prev => [...prev, mockCreated]);
        setSelectedStrategy(mockCreated);
        setShowModal(false);
        setNewStrategyName("");
        setNewStrategyDesc("");
      } else {
        setError(err.message || "Strateji kaydedilemedi.");
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="space-y-6">
      {/* Header */}
      <div className="flex flex-col md:flex-row md:items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-black text-white tracking-tight flex items-center gap-2">
            <Lightbulb className="w-5 h-5 text-amber-400" />
            Strateji Laboratuvarı & Kural Motoru
          </h1>
          <p className="text-xs text-slate-400 mt-0.5">
            Önceden tanımlanmış kurumsal quant stratejilerini inceleyin veya özel gösterge kuralları oluşturun.
          </p>
        </div>

        <button
          onClick={() => setShowModal(true)}
          className="flex items-center gap-2 px-4 py-2 rounded-lg bg-sky-600 hover:bg-sky-500 text-white text-xs font-bold shadow-lg shadow-sky-600/30 transition self-start md:self-auto"
        >
          <Plus className="w-4 h-4" />
          <span>Yeni Strateji Oluştur</span>
        </button>
      </div>

      {error && (
        <ErrorBanner
          title="Strateji Verileri Alınamadı"
          message={error}
          onRetry={loadData}
        />
      )}

      {loading && strategies.length === 0 && (
        <LoadingSkeleton rows={5} text="Stratejiler yükleniyor..." />
      )}

      {!loading && strategies.length === 0 && !error && (
        <EmptyState
          title="Strateji Bulunamadı"
          description="Sistemde henüz tanımlı quant stratejisi bulunmuyor."
          actionText="İlk Stratejiyi Oluştur"
          onAction={() => setShowModal(true)}
        />
      )}

      {strategies.length > 0 && selectedStrategy && (
        <div className="grid grid-cols-1 lg:grid-cols-3 gap-6">
          {/* Left: Strategy Cards List */}
          <div className="space-y-3">
            <span className="text-[11px] font-bold text-slate-400 uppercase tracking-wider block mb-2">
              Mevcut Stratejiler ({strategies.length})
            </span>

            {strategies.map((strat) => {
              const isSelected = selectedStrategy?.id === strat.id;

              return (
                <div
                  key={strat.id}
                  onClick={() => setSelectedStrategy(strat)}
                  className={`p-4 rounded-xl border cursor-pointer transition ${
                    isSelected
                      ? "bg-[#162030] border-sky-500/50 shadow-lg shadow-sky-500/10"
                      : "bg-[#111722] hover:bg-[#151c28] border-[#1e293b]"
                  }`}
                >
                  <div className="flex items-center justify-between mb-1.5">
                    <h3 className={`text-sm font-bold ${isSelected ? "text-sky-300" : "text-white"}`}>
                      {strat.name}
                    </h3>
                    <span className="text-[10px] px-2 py-0.5 rounded font-mono-num font-bold bg-slate-800 text-slate-300 border border-slate-700">
                      {strat.targetTimeframe || "Daily"}
                    </span>
                  </div>

                  <p className="text-xs text-slate-400 line-clamp-2 leading-relaxed">
                    {strat.description}
                  </p>

                  <div className="mt-3 pt-2 border-t border-[#1e293b] flex items-center justify-between text-[11px]">
                    <span className="text-slate-500">{strat.rulesCount ?? (strat.rules?.length ?? 0)} Kurumsal Kural</span>
                    <span className="flex items-center gap-1 text-emerald-400 font-semibold">
                      <CheckCircle2 className="w-3 h-3" /> {strat.isActive ? "Aktif" : "Pasif"}
                    </span>
                  </div>
                </div>
              );
            })}
          </div>

          {/* Right: Selected Strategy Rule Matrix & Backtest Shortcut */}
          <div className="lg:col-span-2 space-y-6">
            <div className="terminal-card p-5">
              <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 pb-4 border-b border-[#1e293b]">
                <div>
                  <span className="text-[10px] font-bold uppercase tracking-wider text-sky-400 block mb-1">
                    Seçili Strateji Detayı
                  </span>
                  <h2 className="text-lg font-black text-white">{selectedStrategy.name}</h2>
                </div>

                <Link
                  href={`/backtests?strategy=${selectedStrategy.id}`}
                  className="flex items-center gap-2 px-3.5 py-1.5 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold shadow-lg shadow-emerald-600/30 transition self-start"
                >
                  <FlaskConical className="w-3.5 h-3.5" />
                  <span>Bu Stratejiyi Backtest Et</span>
                </Link>
              </div>

              <p className="text-xs text-slate-300 mt-3 leading-relaxed">
                {selectedStrategy.description}
              </p>

              {/* Strategy-specific rules (used as entry triggers in scanner and backtest) */}
              <div className="mt-6">
                <h3 className="text-xs font-bold text-slate-400 uppercase tracking-wider mb-1">
                  Bu Stratejinin Kuralları ({(selectedStrategy.rules ?? []).length})
                </h3>
                <p className="text-[11px] text-slate-500 mb-3">
                  Backtest ve taramada giriş tetikleyicisidir: zorunlu kuralların tamamı sağlanmalı ve eşleşen kuralların
                  ağırlık toplamı en az 20 olmalıdır. Kurallar günlük kapanışta değerlendirilir.
                </p>

                {(selectedStrategy.rules ?? []).length === 0 ? (
                  <p className="text-xs text-slate-400 p-3 rounded-lg bg-[#0d121c] border border-slate-800">
                    Bu strateji için tanımlı kural yok; yalnızca ortak puanlama modeli uygulanır.
                  </p>
                ) : (
                  <div className="space-y-2">
                    {(selectedStrategy.rules ?? []).map((rule, idx) => (
                      <div
                        key={rule.id ?? idx}
                        className="p-3 rounded-lg bg-[#0d121c] border border-slate-800 flex items-center justify-between gap-3 text-xs"
                      >
                        <div className="flex items-center gap-3">
                          <span className="w-6 h-6 rounded-full bg-sky-500/20 text-sky-400 font-mono-num font-bold flex items-center justify-center text-xs shrink-0">
                            {idx + 1}
                          </span>
                          <span className="font-mono-num text-white">{describeRule(rule)}</span>
                        </div>
                        <div className="flex items-center gap-2 shrink-0">
                          {rule.isRequired && (
                            <span className="text-[10px] font-bold text-amber-400 bg-amber-500/10 px-2 py-0.5 rounded">Zorunlu</span>
                          )}
                          <span className="font-mono-num font-bold text-emerald-400 bg-emerald-500/10 px-2 py-0.5 rounded">
                            Ağırlık: {rule.weight}
                          </span>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              {/* Shared scoring model (applies to every strategy) */}
              <div className="mt-6">
                <h3 className="text-xs font-bold text-slate-400 uppercase tracking-wider mb-1">
                  Ortak Puanlama Modeli (tüm stratejilerde aynı)
                </h3>
                <p className="text-[11px] text-slate-500 mb-3">
                  Hisse skoru (0-100) ve sinyal sınıfı bu dört bileşenden hesaplanır; stratejiye göre değişmez.
                </p>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                  {SHARED_SCORING_MODEL.map((part) => (
                    <div key={part.title} className="p-3 rounded-lg bg-[#0d121c] border border-slate-800 text-xs">
                      <div className="flex items-center justify-between">
                        <span className="font-bold text-white">{part.title}</span>
                        <span className="font-mono-num font-bold text-slate-300">en fazla {part.max} puan</span>
                      </div>
                      <span className="text-slate-400 text-[11px] block mt-1">{part.detail}</span>
                    </div>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Create Modal */}
      {showModal && (
        <div className="fixed inset-0 bg-black/75 backdrop-blur-sm z-50 flex items-center justify-center p-4">
          <div className="bg-[#111722] border border-[#283548] rounded-2xl w-full max-w-lg p-6 shadow-2xl space-y-4">
            <h2 className="text-base font-bold text-white flex items-center gap-2">
              <Plus className="w-4 h-4 text-sky-400" />
              Yeni Algoritmik Strateji Tanımla
            </h2>

            <form onSubmit={handleCreate} className="space-y-4 text-xs">
              <div>
                <label className="text-slate-400 font-semibold block mb-1">
                  Strateji Adı
                </label>
                <input
                  type="text"
                  placeholder="Örn: MACD + RSI Dip Tepkisi"
                  value={newStrategyName}
                  onChange={(e) => setNewStrategyName(e.target.value)}
                  className="w-full bg-[#0d121c] border border-[#1e293b] focus:border-sky-500 rounded-lg px-3 py-2 text-white outline-none"
                  required
                />
              </div>

              <div>
                <label className="text-slate-400 font-semibold block mb-1">
                  Açıklama & Yatırım Tezi
                </label>
                <textarea
                  rows={3}
                  placeholder="Stratejinin giriş, çıkış koşulları ve mantıksal temeli..."
                  value={newStrategyDesc}
                  onChange={(e) => setNewStrategyDesc(e.target.value)}
                  className="w-full bg-[#0d121c] border border-[#1e293b] focus:border-sky-500 rounded-lg px-3 py-2 text-white outline-none resize-none"
                />
              </div>

              <fieldset className="space-y-2">
                <legend>Giriş koşulu (günlük kapanışta değerlendirilir)</legend>
                <select aria-label="Gösterge" value={ruleIndicator} onChange={e => setRuleIndicator(e.target.value)} className="bg-slate-800 p-2 rounded">
                  {["RSI14", "ADX14", "VolumeRatio", "Close"].map(x => <option key={x}>{x}</option>)}
                </select>
                <select aria-label="Karşılaştırma" value={ruleOperator} onChange={e => setRuleOperator(e.target.value)} className="bg-slate-800 p-2 rounded">
                  <option value="GreaterThan">Büyüktür</option><option value="LessThan">Küçüktür</option>
                </select>
                <input aria-label="Eşik değer" type="number" step="0.01" required value={ruleValue} onChange={e => setRuleValue(Number(e.target.value))} className="bg-slate-800 p-2 rounded w-24" />
              </fieldset>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setShowModal(false)}
                  className="px-4 py-2 rounded-lg bg-[#1a2332] text-slate-300 hover:text-white"
                >
                  İptal
                </button>
                <button
                  type="submit"
                  disabled={submitting}
                  className="px-4 py-2 rounded-lg bg-sky-600 hover:bg-sky-500 text-white font-bold transition disabled:opacity-50"
                >
                  {submitting ? "Kaydediliyor..." : "Stratejiyi Kaydet"}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
