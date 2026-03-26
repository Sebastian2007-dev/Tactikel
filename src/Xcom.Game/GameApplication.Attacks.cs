using System.Numerics;
using Vortice.Direct3D11;

namespace Xcom.Game;

public sealed partial class GameApplication
{
    private readonly Random _random = new();
    private AttackPreviewData? _attackPreview;
    private AttackPresentation? _attackPresentation;
    private readonly List<FloatingWorldPopup> _floatingPopups = [];

    private AttackPreviewData? BuildHoveredAttackPreview()
    {
        if (!_isShootMode || _selectedUnit is not { IsAlive: true, Team: UnitTeam.Player } attacker || _hoveredCell is not GridCoord hovered)
            return null;

        Unit? target = GetUnitAt(hovered);
        if (target is null || target.Team != UnitTeam.Enemy)
            return null;

        return BuildAttackPreview(attacker, target);
    }

    private AttackPreviewData BuildAttackPreview(Unit attacker, Unit target)
    {
        CombatStats combat     = attacker.Stats.Combat;
        CoverState  coverState = EvaluateCoverState(attacker, target);
        bool inRange  = combat.IsTargetInRange(attacker.GridPosition, target.GridPosition);
        bool hasSight = combat.AttackType == AttackType.Melee
                     || HasLineOfSight(attacker.GridPosition, target.GridPosition);

        int rangePenalty = inRange ? combat.GetRangePenalty(attacker.GridPosition, target.GridPosition) : 0;
        int hitChance  = combat.Aim
                       - rangePenalty
                       + GetCoverHitModifier(coverState)
                       - target.Stats.Dodge.DodgeChance;
        int critChance = combat.CritChance + GetCoverCritModifier(coverState);

        if (!inRange || !hasSight)
        {
            hitChance  = 0;
            critChance = 0;
        }

        int armorReduction  = Math.Max(0, target.Stats.Armor.TotalArmor - combat.ArmorPenetration);
        int effectiveDamage = Math.Max(1, combat.Damage - armorReduction);

        return new AttackPreviewData
        {
            Attacker          = attacker,
            Target            = target,
            CoverState        = coverState,
            HitChancePercent  = Math.Clamp(hitChance, 0, 100),
            CritChancePercent = Math.Clamp(critChance, 0, 100),
            RawDamage         = combat.Damage,
            ArmorReduction    = armorReduction,
            EffectiveDamage   = effectiveDamage,
            IsAvailable       = inRange && hasSight,
        };
    }

    private static int GetCoverHitModifier(CoverState coverState)
    {
        return coverState switch
        {
            CoverState.Full => -35,
            CoverState.Half => -20,
            CoverState.Flanked => 12,
            _ => 0,
        };
    }

    private static int GetCoverCritModifier(CoverState coverState)
    {
        return coverState switch
        {
            CoverState.Full => -15,
            CoverState.Half => -8,
            CoverState.Flanked => 18,
            _ => 0,
        };
    }

    private CoverState EvaluateCoverState(Unit attacker, Unit target)
    {
        GridCoord attackSide = GetDirectionalNeighborToward(target.GridPosition, attacker.GridPosition);
        if (_grid.IsInside(attackSide) && _blockedCells.Contains(attackSide))
            return CoverState.Full;

        GridCoord[] sideCells = GetPerpendicularNeighbors(target.GridPosition, attacker.GridPosition);
        if (sideCells.Any(cell => _grid.IsInside(cell) && _blockedCells.Contains(cell)))
            return CoverState.Half;

        bool hasAnyCover = GetNeighbors(target.GridPosition).Any(cell => _grid.IsInside(cell) && _blockedCells.Contains(cell));
        return hasAnyCover ? CoverState.Flanked : CoverState.None;
    }

    private static GridCoord GetDirectionalNeighborToward(GridCoord origin, GridCoord toward)
    {
        int dx = toward.X - origin.X;
        int dz = toward.Z - origin.Z;

        if (int.Abs(dx) >= int.Abs(dz))
            return new GridCoord(origin.X + Math.Sign(dx), origin.Z);

        return new GridCoord(origin.X, origin.Z + Math.Sign(dz));
    }

    private static GridCoord[] GetPerpendicularNeighbors(GridCoord origin, GridCoord toward)
    {
        int dx = toward.X - origin.X;
        int dz = toward.Z - origin.Z;

        if (int.Abs(dx) >= int.Abs(dz))
            return [new GridCoord(origin.X, origin.Z - 1), new GridCoord(origin.X, origin.Z + 1)];

        return [new GridCoord(origin.X - 1, origin.Z), new GridCoord(origin.X + 1, origin.Z)];
    }

    private void StartAttackPresentation(Unit attacker, Unit target)
    {
        AttackPreviewData preview = BuildAttackPreview(attacker, target);
        if (!preview.IsAvailable || !attacker.Stats.ActionPoints.CanAct)
            return;

        bool willHit = _random.Next(100) < preview.HitChancePercent;
        bool willCrit = willHit && _random.Next(100) < preview.CritChancePercent;

        _attackPreview = preview;
        _attackPresentation = new AttackPresentation
        {
            Preview = preview,
            WillHit = willHit,
            WillCrit = willCrit,
            ResolvedDamage = preview.EffectiveDamage + (willCrit ? preview.Attacker.Stats.Combat.CritDamage : 0),
            MissImpactPoint = GetMissImpactPoint(preview),
        };
        _selectedCell = target.GridPosition;
        _previewPath.Clear();
        _hoveredCell = null;
    }

    private Vector3 GetMissImpactPoint(AttackPreviewData preview)
    {
        Vector3 from = preview.Attacker.WorldPosition;
        Vector3 to = preview.Target.WorldPosition;
        Vector3 flat = NormalizeFlat(to - from);
        Vector3 side = new(-flat.Z, 0f, flat.X);

        if (preview.CoverState is CoverState.Full or CoverState.Half)
            return preview.Target.WorldPosition + side * 0.45f + flat * 0.25f + new Vector3(0f, 0.55f, 0f);

        float missSign = _random.Next(2) == 0 ? -1f : 1f;
        return preview.Target.WorldPosition + side * 0.65f * missSign + flat * 0.75f + new Vector3(0f, 0.08f, 0f);
    }

    private void UpdateAttackPresentation(float dt)
    {
        if (_attackPresentation is null)
            return;

        _attackPresentation.Age += dt;

        float applyTime = AttackPresentation.PreviewDuration
            + AttackPresentation.AimDuration
            + AttackPresentation.FireDuration
            + AttackPresentation.ResolveDuration * 0.72f;

        if (!_attackPresentation.OutcomeApplied && _attackPresentation.Age >= applyTime)
            ApplyAttackOutcome(_attackPresentation);

        // EndMission() inside ApplyAttackOutcome may have nulled _attackPresentation
        if (_attackPresentation is null)
            return;

        if (_attackPresentation.Phase != AttackSequencePhase.Complete)
            return;

        _attackPresentation = null;
        _attackPreview = null;
    }

    private void ApplyAttackOutcome(AttackPresentation presentation)
    {
        presentation.OutcomeApplied = true;
        presentation.Preview.Attacker.Stats.ActionPoints.TrySpend(1);

        Vector3 popupPosition = GetTargetHitPoint(presentation.Preview.Target);

        if (presentation.WillHit)
        {
            PerformAttack(presentation.Preview.Attacker, presentation.Preview.Target, presentation.WillCrit);
            SpawnPopup(
                presentation.WillCrit ? $"!{presentation.ResolvedDamage}" : presentation.ResolvedDamage.ToString(),
                popupPosition,
                presentation.WillCrit ? new Vector4(1.0f, 0.78f, 0.24f, 1f) : new Vector4(1.0f, 0.40f, 0.36f, 1f),
                presentation.WillCrit ? 1.4f : 1.0f);
        }
        else
        {
            _selectedCell = presentation.Preview.Target.GridPosition;
            SpawnPopup("MISS", popupPosition, new Vector4(0.82f, 0.82f, 0.86f, 1f), 0.9f);
        }

        _isShootMode = false;
    }

    private void SpawnPopup(string text, Vector3 position, Vector4 color, float scale)
    {
        _floatingPopups.Add(new FloatingWorldPopup
        {
            Text = text,
            WorldPosition = position,
            Color = color,
            Scale = scale,
        });
    }

    private void UpdateFloatingPopups(float dt)
    {
        for (int i = _floatingPopups.Count - 1; i >= 0; i--)
        {
            FloatingWorldPopup popup = _floatingPopups[i];
            popup.Age += dt;
            if (popup.Age >= popup.Lifetime)
                _floatingPopups.RemoveAt(i);
        }
    }

    private Matrix4x4 GetRenderViewProjection(float aspect)
    {
        if (_attackPresentation is null)
            return _camera.GetViewProjection(aspect);

        float strength = GetCinematicStrength(_attackPresentation);
        Vector3 attacker = _attackPresentation.Preview.Attacker.WorldPosition;
        Vector3 target = _attackPresentation.Preview.Target.WorldPosition;
        Vector3 midpoint = Vector3.Lerp(attacker, target, 0.5f);
        Vector3 desiredFocus = Vector3.Lerp(_camera.FocusPoint, midpoint, 0.28f);
        Vector3 focusOffset = (desiredFocus - _camera.FocusPoint) * strength;
        float zoomOffset = -2.4f * strength;
        return _camera.GetViewProjection(aspect, focusOffset, zoomOffset);
    }

    private static float GetCinematicStrength(AttackPresentation presentation)
    {
        return presentation.Phase switch
        {
            AttackSequencePhase.Preview => EaseOut(presentation.PhaseProgress) * 0.45f,
            AttackSequencePhase.Aim => 0.45f + EaseOut(presentation.PhaseProgress) * 0.55f,
            AttackSequencePhase.Fire => 1f,
            AttackSequencePhase.Resolve => 0.90f,
            AttackSequencePhase.Recover => 1f - EaseIn(presentation.PhaseProgress),
            _ => 0f,
        };
    }

    private void BuildAttackOverlayObjects()
    {
        AttackPreviewData? preview = _attackPresentation?.Preview ?? _attackPreview;
        if (preview is not null)
        {
            _overlayObjects.Add(BuildCellMarker(preview.Target.GridPosition, 0.09f, new Vector4(0.96f, 0.18f, 0.18f, 1f)));
            _overlayObjects.Add(BuildTargetBracket(preview.Target));
        }

        if (_attackPresentation is null)
            return;

        Vector3 muzzle = GetMuzzleWorldPosition(_attackPresentation);
        Vector3 impact = _attackPresentation.WillHit ? GetTargetHitPoint(_attackPresentation.Preview.Target) : _attackPresentation.MissImpactPoint;

        if (_attackPresentation.Phase is AttackSequencePhase.Fire or AttackSequencePhase.Resolve)
        {
            _overlayObjects.Add(BuildBeam(muzzle, impact, 0.06f, new Vector4(1.0f, 0.92f, 0.48f, 1f)));
            _overlayObjects.Add(BuildImpactMarker(impact, _attackPresentation.WillHit, _attackPresentation.WillCrit));
        }

        if (_attackPresentation.Phase == AttackSequencePhase.Fire)
            _overlayObjects.Add(BuildFlashMarker(muzzle, _attackPresentation.WillCrit));
    }

    private void BuildAttackUiObjects()
    {
        AttackPreviewData? preview = _attackPresentation?.Preview ?? _attackPreview;
        if (preview is not null && TryWorldToScreen(GetTargetHitPoint(preview.Target) + new Vector3(0f, 0.45f, 0f), out Vector2 screen))
            BuildAttackPreviewPanel(preview, screen);

        foreach (FloatingWorldPopup popup in _floatingPopups)
        {
            Vector3 popupWorld = popup.WorldPosition + new Vector3(0f, popup.Age * popup.RiseSpeed, 0f);
            if (!TryWorldToScreen(popupWorld, out Vector2 screenPosition))
                continue;

            AddUiText(popup.Text, screenPosition.X - 10f * popup.Scale, screenPosition.Y - 18f, 6f * popup.Scale, popup.Color);
        }
    }

    private void BuildAttackPreviewPanel(AttackPreviewData preview, Vector2 screen)
    {
        bool hasArmor   = preview.ArmorReduction > 0;
        float panelHeight = hasArmor ? 104f : 86f;
        float panelWidth  = 136f;
        float left = MathF.Min(_swapChain.Width - panelWidth - 16f, screen.X + 22f);
        float top  = MathF.Max(16f, screen.Y - panelHeight - 12f);

        _uiObjects.Add(BuildUiRect(left + panelWidth * 0.5f, top + panelHeight * 0.5f, panelWidth, panelHeight, new Vector4(0.11f, 0.12f, 0.15f, 0.96f)));
        _uiObjects.Add(BuildUiRect(left + panelWidth * 0.5f, top + 10f, panelWidth, 4f, new Vector4(0.84f, 0.18f, 0.16f, 1f)));

        AddUiText($"H{preview.HitChancePercent}%",  left + 12f, top + 14f, 5f, new Vector4(0.95f, 0.96f, 0.97f, 1f));
        AddUiText($"C{preview.CritChancePercent}%", left + 12f, top + 34f, 5f, new Vector4(1.0f, 0.82f, 0.24f, 1f));
        AddUiText($"D{preview.EffectiveDamage}",    left + 12f, top + 54f, 5f, new Vector4(1.0f, 0.54f, 0.42f, 1f));

        if (hasArmor)
            AddUiText($"A-{preview.ArmorReduction}", left + 12f, top + 74f, 5f, new Vector4(0.52f, 0.76f, 0.94f, 1f));

        AddUiText("CVR", left + 88f, top + 14f, 4.5f, new Vector4(0.78f, 0.84f, 0.92f, 1f));
        BuildCoverUiIcon(left + 108f, top + 48f, 18f, preview.CoverState);
    }

    private void BuildCoverUiIcon(float centerX, float centerY, float size, CoverState coverState)
    {
        Vector4 outline = coverState switch
        {
            CoverState.Full => new Vector4(0.36f, 0.86f, 1.0f, 1f),
            CoverState.Half => new Vector4(0.32f, 0.72f, 1.0f, 1f),
            CoverState.Flanked => new Vector4(1.0f, 0.82f, 0.20f, 1f),
            _ => new Vector4(0.50f, 0.54f, 0.60f, 1f),
        };

        _uiObjects.Add(BuildUiRect(centerX, centerY, size, size, new Vector4(0.14f, 0.16f, 0.20f, 1f)));
        if (coverState != CoverState.None)
        {
            float fillWidth = coverState == CoverState.Half ? size * 0.45f : size * 0.80f;
            _uiObjects.Add(BuildUiRect(centerX, centerY, fillWidth, size * 0.70f, outline));
        }

        if (coverState == CoverState.Flanked)
            _uiObjects.Add(BuildUiRect(centerX, centerY, size * 0.20f, size * 0.95f, new Vector4(0.20f, 0.12f, 0.06f, 1f)));

        AddUiText(coverState switch
        {
            CoverState.None => "N",
            CoverState.Half => "H",
            CoverState.Full => "F",
            _ => "L",
        }, centerX - 4f, centerY + 14f, 4f, outline);
    }

    private void BuildAttackWorldObjects(ID3D11DeviceContext ctx)
    {
        if (_attackPresentation is null)
            return;

        DrawSceneObject(ctx, BuildWeaponSceneObject(_attackPresentation));
    }

    private Matrix4x4 BuildAnimatedUnitWorld(Unit unit)
    {
        Vector3 worldPosition = unit.WorldPosition;
        float yaw = 0f;
        float pitch = 0f;

        if (_attackPresentation is not null)
        {
            Vector3 attackDirection = NormalizeFlat(_attackPresentation.Preview.Target.WorldPosition - _attackPresentation.Preview.Attacker.WorldPosition);

            if (ReferenceEquals(unit, _attackPresentation.Preview.Attacker))
            {
                float aimPose = GetAimPoseAmount(_attackPresentation);
                float fireKick = GetFireKickAmount(_attackPresentation);
                yaw = MathF.Atan2(attackDirection.X, attackDirection.Z);
                pitch = -0.22f * aimPose + 0.28f * fireKick;
                worldPosition += new Vector3(0f, 0.08f * aimPose, 0f) - attackDirection * (0.08f * fireKick);
            }
            else if (ReferenceEquals(unit, _attackPresentation.Preview.Target) && _attackPresentation.WillHit)
            {
                float reaction = GetTargetReactionAmount(_attackPresentation) * (_attackPresentation.WillCrit ? 1.35f : 1f);
                worldPosition += attackDirection * (0.12f * reaction);
                pitch = 0.18f * reaction;
            }
        }

        return Matrix4x4.CreateScale(0.7f, 1.4f, 0.7f)
            * Matrix4x4.CreateRotationX(pitch)
            * Matrix4x4.CreateRotationY(yaw)
            * Matrix4x4.CreateTranslation(worldPosition.X, worldPosition.Y + 0.7f, worldPosition.Z);
    }

    private SceneObject BuildWeaponSceneObject(AttackPresentation presentation)
    {
        Vector3 muzzle = GetMuzzleWorldPosition(presentation);
        Vector3 direction = NormalizeFlat(presentation.Preview.Target.WorldPosition - presentation.Preview.Attacker.WorldPosition);
        float yaw = MathF.Atan2(direction.X, direction.Z);
        Matrix4x4 world = Matrix4x4.CreateScale(0.12f, 0.10f, 0.55f)
            * Matrix4x4.CreateRotationX(-0.10f - GetAimPoseAmount(presentation) * 0.18f)
            * Matrix4x4.CreateRotationY(yaw)
            * Matrix4x4.CreateTranslation(muzzle - direction * 0.18f);
        return new SceneObject(world, new Vector4(0.20f, 0.22f, 0.24f, 1f));
    }

    private Vector3 GetMuzzleWorldPosition(AttackPresentation presentation)
    {
        Vector3 direction = NormalizeFlat(presentation.Preview.Target.WorldPosition - presentation.Preview.Attacker.WorldPosition);
        Vector3 right = new(-direction.Z, 0f, direction.X);
        float raise = GetAimPoseAmount(presentation);
        float fireKick = GetFireKickAmount(presentation);
        return presentation.Preview.Attacker.WorldPosition
            + direction * (0.34f - 0.08f * fireKick)
            + right * 0.16f
            + new Vector3(0f, 1.02f + 0.18f * raise, 0f);
    }

    private SceneObject BuildTargetBracket(Unit target)
    {
        Vector3 position = target.WorldPosition + new Vector3(0f, 1.35f, 0f);
        Matrix4x4 world = Matrix4x4.CreateScale(0.95f, 0.10f, 0.95f) * Matrix4x4.CreateTranslation(position);
        return new SceneObject(world, new Vector4(0.96f, 0.20f, 0.18f, 1f));
    }

    private SceneObject BuildFlashMarker(Vector3 position, bool critical)
    {
        float size = critical ? 0.28f : 0.20f;
        Vector4 color = critical
            ? new Vector4(1.0f, 0.76f, 0.22f, 1f)
            : new Vector4(1.0f, 0.94f, 0.62f, 1f);
        Matrix4x4 world = Matrix4x4.CreateScale(size, size, size) * Matrix4x4.CreateTranslation(position);
        return new SceneObject(world, color);
    }

    private SceneObject BuildImpactMarker(Vector3 position, bool hit, bool critical)
    {
        float size = critical ? 0.38f : 0.24f;
        Vector4 color = hit
            ? (critical ? new Vector4(1.0f, 0.62f, 0.18f, 1f) : new Vector4(1.0f, 0.34f, 0.24f, 1f))
            : new Vector4(0.72f, 0.72f, 0.78f, 1f);
        Matrix4x4 world = Matrix4x4.CreateScale(size, size, size) * Matrix4x4.CreateTranslation(position);
        return new SceneObject(world, color);
    }

    private SceneObject BuildBeam(Vector3 start, Vector3 end, float thickness, Vector4 color)
    {
        Vector3 delta = end - start;
        float length = delta.Length();
        if (length <= 0.001f)
            return new SceneObject(Matrix4x4.Identity, color);

        Vector3 direction = delta / length;
        Vector3 mid = start + delta * 0.5f;
        Matrix4x4 rotation = CreateRotationFromDirection(direction);
        Matrix4x4 world = Matrix4x4.CreateScale(thickness, thickness, length) * rotation * Matrix4x4.CreateTranslation(mid);
        return new SceneObject(world, color);
    }

    private static Matrix4x4 CreateRotationFromDirection(Vector3 direction)
    {
        float dot = Math.Clamp(Vector3.Dot(Vector3.UnitZ, direction), -1f, 1f);
        if (dot > 0.9999f)
            return Matrix4x4.Identity;
        if (dot < -0.9999f)
            return Matrix4x4.CreateRotationY(MathF.PI);

        Vector3 axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, direction));
        float angle = MathF.Acos(dot);
        return Matrix4x4.CreateFromAxisAngle(axis, angle);
    }

    private bool TryWorldToScreen(Vector3 world, out Vector2 screen)
    {
        screen = default;
        int width = _swapChain.Width;
        int height = _swapChain.Height;
        if (width <= 0 || height <= 0)
            return false;

        Matrix4x4 viewProj = GetRenderViewProjection(width / (float)height);
        Vector4 clip = Vector4.Transform(new Vector4(world, 1f), viewProj);
        if (clip.W <= 0f)
            return false;

        Vector3 ndc = new(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W);
        if (ndc.Z < 0f || ndc.Z > 1f)
            return false;

        screen = new Vector2(
            (ndc.X * 0.5f + 0.5f) * width,
            (1f - (ndc.Y * 0.5f + 0.5f)) * height);
        return true;
    }

    private Vector3 GetTargetHitPoint(Unit target)
    {
        return target.WorldPosition + new Vector3(0f, 1.0f, 0f);
    }

    private static Vector3 NormalizeFlat(Vector3 value)
    {
        Vector3 flat = new(value.X, 0f, value.Z);
        return flat.LengthSquared() <= 0.0001f ? Vector3.UnitZ : Vector3.Normalize(flat);
    }

    private static float GetAimPoseAmount(AttackPresentation presentation)
    {
        return presentation.Phase switch
        {
            AttackSequencePhase.Preview => EaseOut(presentation.PhaseProgress) * 0.35f,
            AttackSequencePhase.Aim => 0.35f + EaseOut(presentation.PhaseProgress) * 0.65f,
            AttackSequencePhase.Fire => 1f,
            AttackSequencePhase.Resolve => 0.90f,
            AttackSequencePhase.Recover => 1f - EaseIn(presentation.PhaseProgress),
            _ => 0f,
        };
    }

    private static float GetFireKickAmount(AttackPresentation presentation)
    {
        return presentation.Phase switch
        {
            AttackSequencePhase.Fire => 1f - EaseIn(presentation.PhaseProgress),
            AttackSequencePhase.Resolve => 0.30f * (1f - presentation.PhaseProgress),
            _ => 0f,
        };
    }

    private static float GetTargetReactionAmount(AttackPresentation presentation)
    {
        if (!presentation.WillHit)
            return 0f;

        return presentation.Phase switch
        {
            AttackSequencePhase.Fire => 0.55f,
            AttackSequencePhase.Resolve => EaseOut(MathF.Min(1f, presentation.PhaseProgress * 1.2f)),
            AttackSequencePhase.Recover => 1f - EaseIn(presentation.PhaseProgress),
            _ => 0f,
        };
    }

    private static float EaseOut(float t) => 1f - MathF.Pow(1f - Math.Clamp(t, 0f, 1f), 2f);
    private static float EaseIn(float t) => MathF.Pow(Math.Clamp(t, 0f, 1f), 2f);

    private void AddUiText(string text, float x, float y, float pixelSize, Vector4 color)
    {
        float cursorX = x;
        foreach (char rawChar in text)
        {
            char c = char.ToUpperInvariant(rawChar);
            string[] glyph = GetGlyph(c);
            for (int row = 0; row < glyph.Length; row++)
            {
                for (int col = 0; col < glyph[row].Length; col++)
                {
                    if (glyph[row][col] != '1')
                        continue;

                    _uiObjects.Add(BuildUiRect(
                        cursorX + col * pixelSize + pixelSize * 0.5f,
                        y + row * pixelSize + pixelSize * 0.5f,
                        pixelSize,
                        pixelSize,
                        color));
                }
            }

            cursorX += (glyph[0].Length + 1) * pixelSize;
        }
    }

    private static string[] GetGlyph(char c)
    {
        return c switch
        {
            '0' => ["111", "101", "101", "101", "111"],
            '1' => ["010", "110", "010", "010", "111"],
            '2' => ["111", "001", "111", "100", "111"],
            '3' => ["111", "001", "111", "001", "111"],
            '4' => ["101", "101", "111", "001", "001"],
            '5' => ["111", "100", "111", "001", "111"],
            '6' => ["111", "100", "111", "101", "111"],
            '7' => ["111", "001", "010", "010", "010"],
            '8' => ["111", "101", "111", "101", "111"],
            '9' => ["111", "101", "111", "001", "111"],
            'H' => ["101", "101", "111", "101", "101"],
            'C' => ["111", "100", "100", "100", "111"],
            'D' => ["110", "101", "101", "101", "110"],
            'V' => ["101", "101", "101", "101", "010"],
            'R' => ["110", "101", "110", "101", "101"],
            'N' => ["101", "111", "111", "111", "101"],
            'F' => ["111", "100", "111", "100", "100"],
            'L' => ["100", "100", "100", "100", "111"],
            'M' => ["101", "111", "111", "101", "101"],
            'I' => ["111", "010", "010", "010", "111"],
            'S' => ["111", "100", "111", "001", "111"],
            '%' => ["101", "001", "010", "100", "101"],
            '!' => ["010", "010", "010", "000", "010"],
            'A' => ["010", "101", "111", "101", "101"],
            '-' => ["000", "000", "111", "000", "000"],
            _ => ["000", "000", "000", "000", "000"],
        };
    }
}
