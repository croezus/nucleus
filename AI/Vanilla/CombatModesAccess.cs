using System;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Nucleus.AI.Vanilla
{
    /// <summary>
    /// Read access to private state of the vanilla <see cref="AIPilotCombatModes"/> (IL 0.34.6), built once.
    /// A missing member (game update) gives a null accessor and a safe default instead of an exception;
    /// <see cref="Problems"/> lists them for the startup log.
    /// </summary>
    internal static class CombatModesAccess
    {
        private static readonly Func<AIPilotCombatModes, int> AttackModeGetter = EnumGetter("attackMode", out AttackModeNames);
        private static readonly Func<AIPilotCombatModes, int> EvadeModeGetter = EnumGetter("evadeMode", out EvadeModeNames);
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, Unit> TargetRef = Ref<AIPilotCombatModes, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, float> TargetDistRef = Ref<AIPilotCombatModes, float>("targetDist");

        private static readonly string[] AttackModeNames;
        private static readonly string[] EvadeModeNames;
        private static string _problems;

        /// <summary>Null when every accessor was built; otherwise the missing members.</summary>
        public static string Problems => _problems;

        public static int GetAttackMode(AIPilotCombatModes state) => AttackModeGetter != null ? AttackModeGetter(state) : -1;

        public static int GetEvadeMode(AIPilotCombatModes state) => EvadeModeGetter != null ? EvadeModeGetter(state) : -1;

        public static Unit GetTarget(AIPilotCombatModes state) => TargetRef != null ? TargetRef(state) : null;

        public static float GetTargetDist(AIPilotCombatModes state) => TargetDistRef != null ? TargetDistRef(state) : float.NaN;


        /// <summary><c>AttackMode.UsingFixedGuns</c> as int; -1 if the enum changed.</summary>
        public static readonly int GunsMode = AttackModeValue("UsingFixedGuns");

        /// <summary><c>AttackMode.NoTarget</c> as int; -1 if the enum changed.</summary>
        public static readonly int NoTargetMode = AttackModeValue("NoTarget");

        /// <summary><c>AttackMode.BreakOffAttack</c> as int; -1 if the enum changed.</summary>
        public static readonly int BreakOffMode = AttackModeValue("BreakOffAttack");

        /// <summary><c>AttackMode.FlyingToTarget</c> as int; -1 if the enum changed.</summary>
        public static readonly int FlyingToTargetMode = AttackModeValue("FlyingToTarget");

        private static readonly MethodInfo SetCombatModeMethod = AccessTools.Method(typeof(AIPilotCombatModes), "SetCombatMode");

        /// <summary>Calls the private <c>SetCombatMode</c>; false when the game changed. Reflection: for rare events only.</summary>
        public static bool TrySetAttackMode(AIPilotCombatModes state, int mode)
        {
            if (SetCombatModeMethod == null || mode < 0)
            {
                return false;
            }
            SetCombatModeMethod.Invoke(state, new[] { Enum.ToObject(SetCombatModeMethod.GetParameters()[0].ParameterType, mode) });
            return true;
        }

        public static string AttackModeName(int value) => Name(AttackModeNames, value);

        public static int AttackModeValue(string name)
        {
            if (AttackModeNames == null)
            {
                return -1;
            }
            int i = Array.IndexOf(AttackModeNames, name);
            if (i < 0)
            {
                AddProblem("AIPilotCombatModes.AttackMode." + name);
            }
            return i;
        }

        public static string EvadeModeName(int value) => Name(EvadeModeNames, value);

        /// <summary><c>EvadeMode.IR</c> as int; -1 if the enum changed.</summary>
        public static readonly int IrEvadeMode = EvadeModeValue("IR");

        public static int EvadeModeValue(string name)
        {
            if (EvadeModeNames == null)
            {
                return -1;
            }
            int i = Array.IndexOf(EvadeModeNames, name);
            if (i < 0)
            {
                AddProblem("AIPilotCombatModes.EvadeMode." + name);
            }
            return i;
        }

        private static string Name(string[] names, int value)
        {
            if (value < 0)
            {
                return "-";
            }
            return names != null && value < names.Length && names[value] != null ? names[value] : "#" + value;
        }

        private static AccessTools.FieldRef<TObject, TField> Ref<TObject, TField>(string field) where TObject : class
        {
            try
            {
                if (AccessTools.Field(typeof(TObject), field) == null)
                {
                    AddProblem(typeof(TObject).Name + "." + field);
                    return null;
                }
                return AccessTools.FieldRefAccess<TObject, TField>(field);
            }
            catch (Exception e)
            {
                AddProblem(typeof(TObject).Name + "." + field + " (" + e.Message + ")");
                return null;
            }
        }

        /// <summary>Getter for a private enum field as int, plus the enum's names indexed by value.</summary>
        private static Func<AIPilotCombatModes, int> EnumGetter(string field, out string[] names)
        {
            names = null;
            try
            {
                FieldInfo info = AccessTools.Field(typeof(AIPilotCombatModes), field);
                if (info == null || !info.FieldType.IsEnum)
                {
                    AddProblem("AIPilotCombatModes." + field);
                    return null;
                }
                Array values = Enum.GetValues(info.FieldType);
                int max = 0;
                foreach (object v in values)
                {
                    max = Math.Max(max, Convert.ToInt32(v));
                }
                names = new string[max + 1];
                foreach (object v in values)
                {
                    names[Convert.ToInt32(v)] = Enum.GetName(info.FieldType, v);
                }

                var method = new DynamicMethod("Nucleus_get_" + field, typeof(int), new[] { typeof(AIPilotCombatModes) }, typeof(AIPilotCombatModes), true);
                ILGenerator il = method.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, info);
                il.Emit(OpCodes.Ret);
                return (Func<AIPilotCombatModes, int>)method.CreateDelegate(typeof(Func<AIPilotCombatModes, int>));
            }
            catch (Exception e)
            {
                AddProblem("AIPilotCombatModes." + field + " (" + e.Message + ")");
                return null;
            }
        }

        private static void AddProblem(string what)
        {
            _problems = _problems == null ? what : _problems + ", " + what;
        }
    }
}
