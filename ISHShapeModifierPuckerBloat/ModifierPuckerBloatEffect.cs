using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using SkiaSharp;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Effects;
using Iyahon_ShapeCore;

namespace ISHShapeModifierPuckerBloat
{
    [VideoEffect("ISH 2. 適用: パンク膨張", ["シェイプISH"], ["Pucker", "Bloat", "Addon"])]
    internal class ModifierPuckerBloatEffect : VideoEffectBase
    {
        public override string Label => "ISH 2. 適用: パンク膨張"; [Display(GroupName = "効果", Name = "強度")]
        [AnimationSlider("F2", "", -1.0f, 1.0f)]
        public Animation Strength { get; } = new Animation(0.5f, -1.0f, 1.0f); [Display(GroupName = "効果", Name = "ふっくら感")]
        [AnimationSlider("F0", "%", 0, 200)]
        public Animation CurveTension { get; } = new Animation(0, 0, 200);

        [Display(GroupName = "効果", Name = "分割数 (ギザギザ量)")]
        [AnimationSlider("F0", "回", 1, 10)]
        public Animation Subdivisions { get; } = new Animation(1, 1, 30); [Display(GroupName = "効果", Name = "変形基準点", Description = "ON:全体の中央から変形 / OFF:各文字・パーツの中央から個別に変形")]
        [ToggleSlider]
        public bool UseGlobalCenter { get => _useGlobalCenter; set => Set(ref _useGlobalCenter, value); }
        private bool _useGlobalCenter = false;

        public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => [];
        public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new AddonPuckerBloatProcessor(this);
        protected override IEnumerable<IAnimatable> GetAnimatables() => [Strength, CurveTension, Subdivisions];
    }

    internal class AddonPuckerBloatProcessor : IVideoEffectProcessor
    {
        private readonly ModifierPuckerBloatEffect _item;
        private Vortice.Direct2D1.ID2D1Image? _input;

        public AddonPuckerBloatProcessor(ModifierPuckerBloatEffect item) { _item = item; }
        public Vortice.Direct2D1.ID2D1Image Output => _input ?? throw new NullReferenceException("Input is null");
        public void SetInput(Vortice.Direct2D1.ID2D1Image? input) { _input = input; }

        public DrawDescription Update(EffectDescription desc)
        {
            if (_input == null) return desc.DrawDescription;

            long layer = desc.Layer;
            int frame = desc.ItemPosition.Frame;

            float strength = (float)_item.Strength.GetValue(frame, desc.ItemDuration.Frame, desc.FPS);
            float tension = (float)_item.CurveTension.GetValue(frame, desc.ItemDuration.Frame, desc.FPS) / 100f;
            int subDivs = (int)_item.Subdivisions.GetValue(frame, desc.ItemDuration.Frame, desc.FPS);
            if (subDivs < 1) subDivs = 1;
            bool useGlobalCenter = _item.UseGlobalCenter;

            // ==============================================================
            // ★奇跡の瞬間：別のプラグイン(Core)のマネージャーからパスを取り出す！
            // ==============================================================
            using var originalPath = ShapeManager.GetPath(layer, frame);

            // Coreの「抽出」が上に置かれておらず、パスが存在しない場合はそのままスルー
            if (originalPath == null) return desc.DrawDescription;

            using var resultPath = new SKPath { FillType = SKPathFillType.EvenOdd };
            SKPoint globalCenter = new SKPoint(originalPath.Bounds.MidX, originalPath.Bounds.MidY);

            var subPaths = ExtractSubPaths(originalPath);

            foreach (var sub in subPaths)
            {
                if (sub.Points.Count < 2) continue;

                SKPoint center = globalCenter;
                if (!useGlobalCenter)
                {
                    float minX = float.MaxValue, minY = float.MaxValue;
                    float maxX = float.MinValue, maxY = float.MinValue;
                    foreach (var p in sub.Points)
                    {
                        if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                        if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                    }
                    center = new SKPoint((minX + maxX) / 2f, (minY + maxY) / 2f);
                }

                resultPath.MoveTo(Morph(sub.Points[0], center, -strength));

                for (int i = 0; i < sub.Points.Count; i++)
                {
                    var p1 = sub.Points[i];
                    var p2 = sub.Points[(i + 1) % sub.Points.Count];

                    if (!sub.Closed && i == sub.Points.Count - 1) break;

                    if (SKPoint.Distance(p1, p2) < 1.0f)
                    {
                        resultPath.LineTo(Morph(p2, center, -strength));
                        continue;
                    }

                    for (int j = 0; j < subDivs; j++)
                    {
                        float t1 = (float)j / subDivs;
                        float t2 = (float)(j + 1) / subDivs;

                        var sp1 = new SKPoint(p1.X + (p2.X - p1.X) * t1, p1.Y + (p2.Y - p1.Y) * t1);
                        var sp2 = new SKPoint(p1.X + (p2.X - p1.X) * t2, p1.Y + (p2.Y - p1.Y) * t2);

                        var cp1 = new SKPoint(sp1.X + (sp2.X - sp1.X) * tension, sp1.Y + (sp2.Y - sp1.Y) * tension);
                        var cp2 = new SKPoint(sp2.X - (sp2.X - sp1.X) * tension, sp2.Y - (sp2.Y - sp1.Y) * tension);

                        resultPath.CubicTo(
                            Morph(cp1, center, strength),
                            Morph(cp2, center, strength),
                            Morph(sp2, center, -strength)
                        );
                    }
                }
                if (sub.Closed) resultPath.Close();
            }

            // ==============================================================
            // ★変形したパスを、別のプラグイン(Core)のマネージャーに上書き保存する！
            // ==============================================================
            ShapeManager.SetPath(layer, frame, resultPath);
            return desc.DrawDescription;
        }

        private SKPoint Morph(SKPoint pt, SKPoint center, float s)
        {
            float dx = pt.X - center.X; float dy = pt.Y - center.Y;
            return new SKPoint(center.X + dx * (1f + s), center.Y + dy * (1f + s));
        }

        private class SubPath { public List<SKPoint> Points = new List<SKPoint>(); public bool Closed = false; }
        private List<SubPath> ExtractSubPaths(SKPath path)
        {
            var list = new List<SubPath>(); SubPath current = null;
            using var iterator = path.CreateIterator(false); SKPathVerb verb; SKPoint[] pts = new SKPoint[4];
            while ((verb = iterator.Next(pts)) != SKPathVerb.Done)
            {
                if (verb == SKPathVerb.Move) { if (current != null && current.Points.Count > 0) list.Add(current); current = new SubPath(); current.Points.Add(pts[0]); }
                else if (verb == SKPathVerb.Line && current != null) current.Points.Add(pts[1]);
                else if (verb == SKPathVerb.Close && current != null) { current.Closed = true; list.Add(current); current = null; }
            }
            if (current != null && current.Points.Count > 0) list.Add(current);
            return list;
        }

        public void ClearInput() { _input = null; }
        public void Dispose() { }
    }
}