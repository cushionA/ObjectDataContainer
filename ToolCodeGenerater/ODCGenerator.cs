using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Linq;

namespace ToolCodeGenerator.GenContainer
{
    /// <summary>
    /// オブジェクトデータコンテナのコード生成を行うSource Generator
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public partial class ODCGenerator : IIncrementalGenerator
    {
        /// <summary>
        /// Source Generatorの初期化を行います
        /// </summary>
        /// <param name="context">初期化コンテキスト</param>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // ContainerSettingAttributeが付いたクラスを検出
            IncrementalValuesProvider<GeneratorAttributeSyntaxContext> source = context.SyntaxProvider.ForAttributeWithMetadataName(
                "ODC.Attributes.ContainerSettingAttribute",　// 解析対象クラスについたアトリビュート
                static (node, token) => node is ClassDeclarationSyntax, // クラスの解析情報だけをフィルター
                static (classContext, token) => classContext);// クラスの解析情報をそのまま渡すという意味のデリゲート

            context.RegisterSourceOutput(source, GenerateContainer);
        }

        /// <summary>
        /// コンテナクラスのコード生成を実行します
        /// </summary>
        /// <param name="context">生成コンテキスト</param>
        /// <param name="source">属性が付与されたクラスの情報</param>
        static void GenerateContainer(SourceProductionContext context, GeneratorAttributeSyntaxContext source)
        {
            INamedTypeSymbol typeSymbol = (INamedTypeSymbol)source.TargetSymbol;
            ClassDeclarationSyntax typeNode = (ClassDeclarationSyntax)source.TargetNode;
            AttributeData attribute = source.Attributes[0];

            // 型配列を取得
            INamedTypeSymbol[] structTypes = GetTypesFromAttribute(attribute.ConstructorArguments[0]);
            INamedTypeSymbol[] classTypes = GetTypesFromAttribute(attribute.ConstructorArguments[1]);

            if ( structTypes.Length == 0 && classTypes.Length == 0 )
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.EmptyTypeArrays,
                    typeNode.Identifier.GetLocation(),
                    typeSymbol.Name));
                return;
            }

            bool generateGameObjectAccessors = !attribute.NamedArguments.Any(pair =>
                pair.Key == "GenerateGameObjectAccessors" && pair.Value.Value is false);

            // 追加アトリビュートを読み取り
            var allAttributes = typeSymbol.GetAttributes();
            int initialCapacity = 130; // デフォルト値
            string? containerDescription = null;
            bool disableReadOnlyView = false;
            bool forEachGenerate = false;

            foreach (var attr in allAttributes)
            {
                string attrName = attr.AttributeClass?.ToDisplayString() ?? "";
                if (attrName == "ODC.Attributes.InitialCapacityAttribute" && attr.ConstructorArguments.Length > 0
                    && attr.ConstructorArguments[0].Value is int capacity)
                {
                    initialCapacity = capacity;
                }
                else if (attrName == "ODC.Attributes.ContainerDescriptionAttribute" && attr.ConstructorArguments.Length > 0)
                {
                    containerDescription = attr.ConstructorArguments[0].Value as string;
                }
                else if (attrName == "ODC.Attributes.DisableReadOnlyViewAttribute")
                {
                    disableReadOnlyView = true;
                }
                else if (attrName == "ODC.Attributes.ForEachGenerateAttribute")
                {
                    forEachGenerate = true;
                }
            }

            // 名前空間取得
            string namespaceName = typeSymbol.ContainingNamespace.IsGlobalNamespace
                ? ""
                : typeSymbol.ContainingNamespace.ToDisplayString();

            // コード生成
            string code = GenerateContainerCode(typeSymbol.Name, namespaceName, structTypes, classTypes,
                generateGameObjectAccessors, initialCapacity, containerDescription, disableReadOnlyView, forEachGenerate);
            context.AddSource($"{typeSymbol.Name}.Container.g.cs", code);
        }

        /// <summary>
        /// 属性引数から型配列を取得します
        /// </summary>
        /// <param name="argument">属性の引数</param>
        /// <returns>型シンボルの配列</returns>
        static INamedTypeSymbol[] GetTypesFromAttribute(TypedConstant argument)
        {
            if (argument.IsNull) { return Array.Empty<INamedTypeSymbol>(); }
            return argument.Values
                .Select(v => v.Value as INamedTypeSymbol)
                .Where(t => t != null)
                .ToArray()!;
        }

        /// <summary>
        /// コンテナクラス全体のコードを生成します
        /// </summary>
        /// <param name="className">クラス名</param>
        /// <param name="namespaceName">名前空間名</param>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>生成されたコード</returns>
        static string GenerateContainerCode(string className, string namespaceName, INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes,
            bool generateGameObjectAccessors, int initialCapacity = 130, string? containerDescription = null, bool disableReadOnlyView = false, bool forEachGenerate = false)
        {
            // 各種コード片を生成（指定された順序で配置）
            string typeDefinitions = GenerateTypeDefinitions(structTypes);
            string constantFields = GenerateConstantFields(initialCapacity);
            string fields = GenerateFields(structTypes, classTypes);
            string properties = GenerateProperties(classTypes);
            // インデクサは現在なし
            string constructor = GenerateConstructor(className);
            // メソッドをまとめて配置
            string initializeMethod = GenerateInitializeMethod(className, structTypes, classTypes);
            string addMethods = GenerateAddMethods(structTypes, classTypes, generateGameObjectAccessors);
            string removeMethods = GenerateRemoveMethods(structTypes, classTypes, generateGameObjectAccessors);
            string getMethods = GenerateGetMethods(structTypes, classTypes, generateGameObjectAccessors, disableReadOnlyView);
            string utilityMethods = GenerateUtilityMethods(structTypes, classTypes, generateGameObjectAccessors);
            string internalMethods = GenerateInternalMethods(structTypes, classTypes.Length);
            string disposeMethod = GenerateDisposeMethod(structTypes, classTypes);
            string forEachMethod = forEachGenerate ? GenerateForEachMethod(structTypes, classTypes) : "";

            // 名前空間の開始と終了
            string namespaceStart = !string.IsNullOrEmpty(namespaceName) ? $"namespace {namespaceName}\n{{\n" : "";
            string namespaceEnd = !string.IsNullOrEmpty(namespaceName) ? "}\n" : "";

            // メインコードテンプレート
            return $$"""
// <auto-generated/>
#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

{{namespaceStart}}    /// <summary>
    /// {{containerDescription ?? "整数キーから複数のデータ型を取得するコンテナ。"}}
    /// </summary>
    public unsafe partial class {{className}} : IDisposable
    {
{{typeDefinitions}}{{constantFields}}{{fields}}{{properties}}{{constructor}}{{initializeMethod}}{{addMethods}}{{removeMethods}}{{getMethods}}{{utilityMethods}}{{internalMethods}}{{forEachMethod}}{{disposeMethod}}    }
{{namespaceEnd}}
""";
        }

        /// <summary>
        /// 型定義部分のコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <returns>型定義のコード</returns>
        static string GenerateTypeDefinitions(INamedTypeSymbol[] structTypes)
        {
            string entryStruct = GenerateEntryStruct();
            string memoryLayoutStruct = GenerateMemoryLayoutStruct(structTypes);

            return $$"""

        #region 型定義

{{entryStruct}}{{memoryLayoutStruct}}
        #endregion

""";
        }

        /// <summary>
        /// Entryエントリー構造体のコードを生成します
        /// </summary>
        /// <returns>Entry構造体のコード</returns>
        static string GenerateEntryStruct()
        {
            return """
        /// <summary>
        /// ハッシュテーブルのエントリを表す構造体
        /// </summary>
        private struct Entry
        {
            /// <summary>ハッシュコード</summary>
            public int HashCode;
            
            /// <summary>値のインデックス</summary>
            public int ValueIndex;
            
            /// <summary>次のエントリのインデックス（衝突時のチェーン）</summary>
            public int NextInBucket;
        }

""";
        }

        /// <summary>
        /// MemoryLayout構造体のコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <returns>MemoryLayout構造体のコード</returns>
        static string GenerateMemoryLayoutStruct(INamedTypeSymbol[] structTypes)
        {
            string offsets = string.Join("\n", structTypes.Select(type =>
                $"            /// <summary>{type.Name}のメモリオフセット</summary>\n" +
                $"            public long {type.Name}Offset;"));

            return $$"""
        /// <summary>
        /// メモリレイアウト情報を管理する構造体
        /// </summary>
        private struct MemoryLayout
        {
{{offsets}}
            public long EntryOffset;
            public long NativeBytes;
            public long BucketCount;
            public long RequiredBytes;
        }

""";
        }

        /// <summary>
        /// 定数フィールドのコードを生成します
        /// </summary>
        /// <returns>定数フィールドのコード</returns>
        static string GenerateConstantFields(int initialCapacity = 130)
        {
            return $$"""

        #region 定数フィールド

        /// <summary>デフォルトの最大容量</summary>
        private const int DEFAULT_MAX_CAPACITY = {{initialCapacity}};

        /// <summary>初期確保する列と索引の上限（バイト）。</summary>
        public const long DefaultMaxAllocationBytes = 64L * 1024 * 1024;

        #endregion

""";
        }

        /// <summary>
        /// フィールド部分のコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>フィールドのコード</returns>
        static string GenerateFields(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes)
        {
            string unsafeLists = string.Join("\n", structTypes.Select(type =>
                $"        /// <summary>{type.Name}データのUnsafeList</summary>\n" +
                $"        private UnsafeList<{type.ToDisplayString()}> _{ToCamelCase(type.Name)};"));

            string arrays = string.Join("\n", classTypes.Select(type =>
                $"        /// <summary>{type.Name}データの配列</summary>\n" +
                $"        private {type.ToDisplayString()}?[] _{ToCamelCase(type.Name)}s;"));

            return $$"""

        #region フィールド

        /// <summary>
        /// バケット配列（各要素はエントリへのインデックス、-1は空）
        /// </summary>
        private int[] _buckets;

        /// <summary>
        /// エントリのリスト（ハッシュ→インデックスのマッピング）
        /// </summary>
        private UnsafeList<Entry> _entries;

        /// <summary>
        /// エントリ削除後の使いまわせるスペースのインデックス
        /// </summary>
        private Stack<int> _freeEntry;

        /// <summary>
        /// 一括確保したメモリブロック
        /// </summary>
        private byte* _bulkMemory;

        /// <summary>現在の要素数</summary>
        private int _count;

        /// <summary>
        /// 最大容量
        /// </summary>
        private int _maxCapacity;

        /// <summary>
        /// メモリアロケータ
        /// </summary>
        private Allocator _allocator;

        /// <summary>
        /// 解放済みフラグ
        /// </summary>
        private bool _isDisposed;

        /// <summary>
        /// データインデックスからハッシュコードへの逆引き配列（BackSwap時の更新用）
        /// </summary>
        private int[] _hashCodes;

        #region 管理対象のデータ

{{unsafeLists}}
{{arrays}}

        #endregion

        #endregion

""";
        }

        /// <summary>
        /// プロパティ部分のコードを生成します
        /// </summary>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>プロパティのコード</returns>
        static string GenerateProperties(INamedTypeSymbol[] classTypes)
        {
            string spanProperties = string.Join("\n", classTypes.Select(type =>
                $"        /// <summary>{type.Name}データのSpanを取得します</summary>\n" +
                $"        public Span<{type.ToDisplayString()}?> Get{type.Name}s => this._{ToCamelCase(type.Name)}s.AsSpan().Slice(0, this._count);"));

            return $$"""

        #region プロパティ（生成）

        /// <summary>
        /// 現在の要素数
        /// </summary>
        public int Count => this._count;

        /// <summary>
        /// 最大容量
        /// </summary>
        public int MaxCapacity => this._maxCapacity;

        /// <summary>
        /// 使用率（0.0～1.0）
        /// </summary>
        public float UsageRatio => (float)this._count / this._maxCapacity;
{{spanProperties}}

        #endregion

""";
        }

        /// <summary>
        /// コンストラクタのコードを生成します
        /// </summary>
        /// <param name="className">クラス名</param>
        /// <returns>コンストラクタのコード</returns>
        static string GenerateConstructor(string className)
        {
            return $$"""

        #region コンストラクタ

        /// <summary>
        /// コンストラクタ
        /// </summary>
        /// <param name="maxCapacity">最大容量(デフォルト: 130)</param>
        /// <param name="allocator">メモリアロケータ(デフォルト: Persistent)</param>
        public {{className}}(int maxCapacity = DEFAULT_MAX_CAPACITY, Allocator allocator = Allocator.Persistent)
            : this(maxCapacity, allocator, DefaultMaxAllocationBytes) { }

        #endregion

""";
        }

        /// <summary>
        /// 初期化メソッドのコードを生成します
        /// </summary>
        /// <param name="className">クラス名</param>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>初期化メソッドのコード</returns>
        static string GenerateInitializeMethod(string className, INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes)
        {
            string unsafeListInits = string.Join("\n", structTypes.Select(type =>
                $"            this._{ToCamelCase(type.Name)} = new UnsafeList<{type.ToDisplayString()}>(" +
                $"\n                ({type.ToDisplayString()}*)(this._bulkMemory + layout.{type.Name}Offset)," +
                $"\n                maxCapacity);" +
                $"\n            this._{ToCamelCase(type.Name)}.Length = 0;"));

            string arrayInits = string.Join("\n", classTypes.Select(type =>
                $"            this._{ToCamelCase(type.Name)}s = new {type.ToDisplayString()}?[maxCapacity];"));

            return $$"""

        #region 初期化

        /// <summary>初期確保するデータ領域。参照先の実体・ランタイム管理領域は含まない。</summary>
        public static long GetRequiredBytes(int maxCapacity) => CalculateMemoryLayout(maxCapacity).RequiredBytes;

        /// <summary>列と索引の合計が指定バイト数を超える場合は確保前に拒否する。</summary>
        public {{className}}(int maxCapacity, Allocator allocator, long maxAllocationBytes)
        {
            if (maxAllocationBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxAllocationBytes), maxAllocationBytes, "The byte limit must be positive.");
            }
            MemoryLayout layout = CalculateMemoryLayout(maxCapacity);
            if (layout.RequiredBytes > maxAllocationBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCapacity), maxCapacity,
                    $"{{className}} requires {layout.RequiredBytes} bytes, exceeding the limit of {maxAllocationBytes} bytes.");
            }
            if (layout.BucketCount > int.MaxValue || (IntPtr.Size == 4 && layout.RequiredBytes > int.MaxValue))
            {
                throw new ArgumentOutOfRangeException(nameof(maxCapacity), maxCapacity, "Storage exceeds platform addressing limits.");
            }

            this._maxCapacity = maxCapacity;
            this._allocator = allocator;
            this._buckets = new int[(int)layout.BucketCount];
            this._buckets.AsSpan().Fill(-1);
            this._freeEntry = new Stack<int>(maxCapacity);
            this._hashCodes = new int[maxCapacity];
{{arrayInits}}

            // 削除済みエントリを先に再利用するため、行数を超えるエントリは要らない。
            // すべての UnsafeList はこの単一の領域を借りる。個別には解放しない。
            this._bulkMemory = (byte*)UnsafeUtility.Malloc(layout.NativeBytes, 64, allocator);
            if (this._bulkMemory == null) { throw new OutOfMemoryException(); }
            UnsafeUtility.MemClear(this._bulkMemory, layout.NativeBytes);
            this._entries = new UnsafeList<Entry>((Entry*)(this._bulkMemory + layout.EntryOffset), maxCapacity);
            this._entries.Length = 0;
{{unsafeListInits}}
        }

        #endregion

""";
        }

        /// <summary>
        /// 追加・更新メソッドのコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>追加・更新メソッドのコード</returns>
        static string GenerateAddMethods(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes, bool generateGameObjectAccessors)
        {
            string[] allParams = structTypes.Select(type => $"{type.ToDisplayString()} {ToCamelCase(type.Name)}")
                .Concat(classTypes.Select(type => $"{type.ToDisplayString()}? {ToCamelCase(type.Name)}"))
                .ToArray();

            string[] paramNames = allParams.Select(p => p.Split(' ')[1]).ToArray();

            string updateAssignments = string.Join("\n",
                structTypes.Select(type => $"                this._{ToCamelCase(type.Name)}[existingIndex] = {ToCamelCase(type.Name)};")
                .Concat(classTypes.Select(type => $"                this._{ToCamelCase(type.Name)}s[existingIndex] = {ToCamelCase(type.Name)};")));

            string addAssignments = string.Join("\n",
                structTypes.Select(type => $"            this._{ToCamelCase(type.Name)}.AddNoResize({ToCamelCase(type.Name)});")
                .Concat(classTypes.Select(type => $"            this._{ToCamelCase(type.Name)}s[dataIndex] = {ToCamelCase(type.Name)};")));

            string gameObjectAdd = generateGameObjectAccessors ? $$"""
        /// <summary>
        /// GameObjectとデータを追加します
        /// </summary>
        /// <param name="obj">キーとなるGameObject</param>
        /// <returns>追加されたデータのインデックス</returns>
        /// <exception cref="ArgumentNullException">objがnullの場合</exception>
        /// <exception cref="InvalidOperationException">最大容量を超えた場合</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Add(GameObject obj{{(allParams.Length > 0 ? ", " : "")}}{{string.Join(", ", allParams)}})
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            return this.AddByHash(obj.GetHashCode(){{(paramNames.Length > 0 ? ", " : "")}}{{string.Join(", ", paramNames)}});
        }

""" : "";

            return $$"""

        #region 追加・更新

{{gameObjectAdd}}        /// <summary>
        /// ハッシュコードでデータを追加します
        /// </summary>
        /// <param name="hashCode">ハッシュコード</param>
        /// <returns>追加されたデータのインデックス</returns>
        /// <exception cref="InvalidOperationException">最大容量を超えた場合</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int AddByHash(int hashCode{{(allParams.Length > 0 ? ", " : "")}}{{string.Join(", ", allParams)}})
        {
            if (this.TryGetIndexByHash(hashCode, out int existingIndex))
            {
{{updateAssignments}}
                return existingIndex;
            }

            if (this._count >= this._maxCapacity)
                throw new InvalidOperationException($"Maximum capacity ({this._maxCapacity}) exceeded");

            int dataIndex = this._count;
{{addAssignments}}

            this._hashCodes[dataIndex] = hashCode;
            this.RegisterToHashTable(hashCode, dataIndex);
            this._count++;
            return dataIndex;
        }

        #endregion

""";
        }

        /// <summary>
        /// 削除メソッドのコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>削除メソッドのコード</returns>
        static string GenerateRemoveMethods(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes, bool generateGameObjectAccessors)
        {
            string swapBackCalls = string.Join("\n", structTypes.Select(type =>
                $"                this._{ToCamelCase(type.Name)}.RemoveAtSwapBack(dataIndex);"));

            string arraySwaps = string.Join("\n", classTypes.Select(type =>
                $"                this._{ToCamelCase(type.Name)}s[dataIndex] = this._{ToCamelCase(type.Name)}s[lastIndex];"));

            string lengthDecrements = string.Join("\n", structTypes.Select(type =>
                $"                this._{ToCamelCase(type.Name)}.Length--;"));

            string nullAssignments = string.Join("\n", classTypes.Select(type =>
                $"            this._{ToCamelCase(type.Name)}s[lastIndex] = null;"));

            string gameObjectRemove = generateGameObjectAccessors ? $$"""
        /// <summary>
        /// GameObjectを削除します（スワップ削除）
        /// </summary>
        /// <param name="obj">削除するGameObject</param>
        /// <returns>削除に成功した場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Remove(GameObject obj)
        {
            if (obj == null) return false;
            return this.RemoveByHash(obj.GetHashCode());
        }

""" : "";

            return $$"""

        #region 削除（スワップ削除）

{{gameObjectRemove}}        /// <summary>
        /// ハッシュコードで削除します（スワップ削除）
        /// </summary>
        /// <param name="hashCode">削除するハッシュコード</param>
        /// <returns>削除に成功した場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RemoveByHash(int hashCode)
        {
            if (!this.TryGetIndexByHash(hashCode, out int dataIndex)) return false;

            int lastIndex = this._count - 1;
            if (dataIndex != lastIndex)
            {
                // 移動する要素のハッシュコードを取得し、ハッシュテーブルを更新
                int movedHash = this._hashCodes[lastIndex];
{{swapBackCalls}}
{{arraySwaps}}
                this._hashCodes[dataIndex] = movedHash;
                this.UpdateEntryDataIndex(movedHash, dataIndex);
            }
            else
            {
{{lengthDecrements}}
            }
{{nullAssignments}}

            this.RemoveFromHashTable(hashCode);
            this._count--;
            return true;
        }

        #endregion

""";
        }

        /// <summary>
        /// データ取得メソッドのコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>データ取得メソッドのコード</returns>
        static string GenerateGetMethods(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes, bool generateGameObjectAccessors, bool disableReadOnlyView = false)
        {
            string[] outParams = structTypes.Select(type => $"out {type.ToDisplayString()} {ToCamelCase(type.Name)}")
                .Concat(classTypes.Select(type => $"out {type.ToDisplayString()}? {ToCamelCase(type.Name)}"))
                .ToArray();

            string[] outParamsWithIndex = outParams.Concat(new[] { "out int index" }).ToArray();
            string[] getValueParams = structTypes.Select(type => $"out {ToCamelCase(type.Name)}")
                .Concat(classTypes.Select(type => $"out {ToCamelCase(type.Name)}"))
                .ToArray();

            string defaultAssignments = string.Join("\n",
                structTypes.Select(type => $"                {ToCamelCase(type.Name)} = default;")
                .Concat(classTypes.Select(type => $"                {ToCamelCase(type.Name)} = null;")));

            string valueAssignments = string.Join("\n",
                structTypes.Select(type => $"                {ToCamelCase(type.Name)} = this._{ToCamelCase(type.Name)}[dataIndex];")
                .Concat(classTypes.Select(type => $"                {ToCamelCase(type.Name)} = this._{ToCamelCase(type.Name)}s[dataIndex];")));

            string failureAssignments = string.Join("\n",
                structTypes.Select(type => $"            {ToCamelCase(type.Name)} = default;")
                .Concat(classTypes.Select(type => $"            {ToCamelCase(type.Name)} = null;")));

            string individualGetMethodsStruct = string.Join("\n", structTypes.Select(type =>
                $"\n        #region 構造体：{type.Name}のデータ取得\n\n" +
                $"        /// <summary>\n" +
                $"        /// インデックスから{type.Name}データを直接取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"index\">データのインデックス</param>\n" +
                $"        /// <returns>{type.Name}データの参照</returns>\n" +
                $"        /// <exception cref=\"ArgumentOutOfRangeException\">インデックスが範囲外の場合</exception>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public ref {type.ToDisplayString()} Get{type.Name}ByIndex(int index)\n" +
                $"        {{\n" +
                $"            if (index < 0 || index >= this._count)\n" +
                $"                throw new ArgumentOutOfRangeException(nameof(index));\n" +
                $"            return ref this._{ToCamelCase(type.Name)}.ElementAt(index);\n" +
                $"        }}\n\n" +
                $"        /// <summary>\n" +
                $"        /// インデックスから{type.Name}データを安全に取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"index\">データのインデックス</param>\n" +
                $"        /// <param name=\"value\">{type.Name}データ</param>\n" +
                $"        /// <returns>取得に成功した場合true</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public bool TryGet{type.Name}ByIndex(int index, out {type.ToDisplayString()} value)\n" +
                $"        {{\n" +
                $"            if (index < 0 || index >= this._count)\n" +
                $"            {{\n" +
                $"                value = default;\n" +
                $"                return false;\n" +
                $"            }}\n" +
                $"            value = this._{ToCamelCase(type.Name)}[index];\n" +
                $"            return true;\n" +
                $"        }}\n\n" +
                (generateGameObjectAccessors ?
                $"        /// <summary>\n" +
                $"        /// GameObject から {type.Name}データを取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"obj\">キーとなるGameObject</param>\n" +
                $"        /// <param name=\"value\">{type.Name}データ</param>\n" +
                $"        /// <returns>取得に成功した場合true</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public bool TryGet{type.Name}ByGameObject(GameObject obj, out {type.ToDisplayString()} value)\n" +
                $"        {{\n" +
                $"            if (obj == null)\n" +
                $"            {{\n" +
                $"                value = default;\n" +
                $"                return false;\n" +
                $"            }}\n" +
                $"            return this.TryGet{type.Name}ByHash(obj.GetHashCode(), out value);\n" +
                $"        }}\n\n" : "") +
                $"        /// <summary>\n" +
                $"        /// ハッシュコードから{type.Name}データを取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"hashCode\">ハッシュコード</param>\n" +
                $"        /// <param name=\"value\">{type.Name}データ</param>\n" +
                $"        /// <returns>取得に成功した場合true</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public bool TryGet{type.Name}ByHash(int hashCode, out {type.ToDisplayString()} value)\n" +
                $"        {{\n" +
                $"            if (this.TryGetIndexByHash(hashCode, out int dataIndex))\n" +
                $"            {{\n" +
                $"                value = this._{ToCamelCase(type.Name)}[dataIndex];\n" +
                $"                return true;\n" +
                $"            }}\n" +
                $"            value = default;\n" +
                $"            return false;\n" +
                $"        }}\n\n" +
                (disableReadOnlyView ? "" :
                $"        /// <summary>\n" +
                $"        /// {type.Name}データの読み取り専用ビューを取得します（JobSystem用）\n" +
                $"        /// </summary>\n" +
                $"        /// <returns>{type.Name}データのUnsafeList<T>.ReadOnly()</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public UnsafeList<{type.ToDisplayString()}>.ReadOnly Get{type.Name}ReadOnly()\n" +
                $"        {{\n" +
                $"            return this._{ToCamelCase(type.Name)}.AsReadOnly();\n" +
                $"        }}\n\n") +
                $"        #endregion\n"));

            string individualGetMethodsClass = string.Join("\n", classTypes.Select(type =>
                $"\n        #region クラス：{type.Name}のデータ取得\n\n" +
                $"        /// <summary>\n" +
                $"        /// インデックスから{type.Name}データを直接取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"index\">データのインデックス</param>\n" +
                $"        /// <returns>{type.Name}データ</returns>\n" +
                $"        /// <exception cref=\"ArgumentOutOfRangeException\">インデックスが範囲外の場合</exception>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public {type.ToDisplayString()}? Get{type.Name}ByIndex(int index)\n" +
                $"        {{\n" +
                $"            if (index < 0 || index >= this._count)\n" +
                $"                throw new ArgumentOutOfRangeException(nameof(index));\n" +
                $"            return this._{ToCamelCase(type.Name)}s[index];\n" +
                $"        }}\n\n" +
                $"        /// <summary>\n" +
                $"        /// インデックスから{type.Name}データを安全に取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"index\">データのインデックス</param>\n" +
                $"        /// <param name=\"value\">{type.Name}データ</param>\n" +
                $"        /// <returns>取得に成功した場合true</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public bool TryGet{type.Name}ByIndex(int index, out {type.ToDisplayString()}? value)\n" +
                $"        {{\n" +
                $"            if (index < 0 || index >= this._count)\n" +
                $"            {{\n" +
                $"                value = null;\n" +
                $"                return false;\n" +
                $"            }}\n" +
                $"            value = this._{ToCamelCase(type.Name)}s[index];\n" +
                $"            return true;\n" +
                $"        }}\n\n" +
                (generateGameObjectAccessors ?
                $"        /// <summary>\n" +
                $"        /// GameObject から {type.Name}データを取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"obj\">キーとなるGameObject</param>\n" +
                $"        /// <param name=\"value\">{type.Name}データ</param>\n" +
                $"        /// <returns>取得に成功した場合true</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public bool TryGet{type.Name}ByGameObject(GameObject obj, out {type.ToDisplayString()}? value)\n" +
                $"        {{\n" +
                $"            if (obj == null)\n" +
                $"            {{\n" +
                $"                value = null;\n" +
                $"                return false;\n" +
                $"            }}\n" +
                $"            return this.TryGet{type.Name}ByHash(obj.GetHashCode(), out value);\n" +
                $"        }}\n\n" : "") +
                $"        /// <summary>\n" +
                $"        /// ハッシュコードから{type.Name}データを取得します\n" +
                $"        /// </summary>\n" +
                $"        /// <param name=\"hashCode\">ハッシュコード</param>\n" +
                $"        /// <param name=\"value\">{type.Name}データ</param>\n" +
                $"        /// <returns>取得に成功した場合true</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public bool TryGet{type.Name}ByHash(int hashCode, out {type.ToDisplayString()}? value)\n" +
                $"        {{\n" +
                $"            if (this.TryGetIndexByHash(hashCode, out int dataIndex))\n" +
                $"            {{\n" +
                $"                value = this._{ToCamelCase(type.Name)}s[dataIndex];\n" +
                $"                return true;\n" +
                $"            }}\n" +
                $"            value = null;\n" +
                $"            return false;\n" +
                $"        }}\n\n" +
                $"        /// <summary>\n" +
                $"        /// {type.Name}データのSpanを取得します（配列ベース）\n" +
                $"        /// </summary>\n" +
                $"        /// <returns>{type.Name}データのSpan</returns>\n" +
                $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                $"        public Span<{type.ToDisplayString()}?> Get{type.Name}sSpan()\n" +
                $"        {{\n" +
                $"            return this._{ToCamelCase(type.Name)}s.AsSpan().Slice(0, this._count);\n" +
                $"        }}\n\n" +
                $"        #endregion\n"));

            // まとめたビュー取得メソッドの生成
            string batchViewMethods = "";
            if ( !disableReadOnlyView && (structTypes.Length > 0 || classTypes.Length > 0) )
            {
                string structReadOnlyViewMethod = structTypes.Length > 1 ?
                    $"\n        #region まとめたビュー取得メソッド\n\n" +
                    $"        /// <summary>\n" +
                    $"        /// すべてのstruct型データの読み取り専用ビューをタプルで取得します（JobSystem用）\n" +
                    $"        /// </summary>\n" +
                    $"        /// <returns>すべてのstruct型データのデータのUnsafeList<T>.ReadOnly()のタプル</returns>\n" +
                    $"        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n" +
                    $"        public ({string.Join(", ", structTypes.Select(type => $"UnsafeList<{type.ToDisplayString()}>.ReadOnly {ToCamelCase(type.Name)}Reader"))}) GetAllStructReadOnly()\n" +
                    $"        {{\n" +
                    $"            return ({string.Join(", ", structTypes.Select(type => $"this._{ToCamelCase(type.Name)}.AsReadOnly()"))});\n" +
                    $"        }}\n\n" +
                    $"        #endregion\n" : "";

                batchViewMethods = structReadOnlyViewMethod;
            }

            string gameObjectGet = generateGameObjectAccessors ? $$"""
        /// <summary>
        /// GameObjectからすべてのデータを取得します
        /// </summary>
        /// <param name="obj">キーとなるGameObject</param>
        /// <returns>取得に成功した場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetValue(GameObject obj{{(outParamsWithIndex.Length > 0 ? ", " : "")}}{{string.Join(", ", outParamsWithIndex)}})
        {
            if (obj == null)
            {
{{defaultAssignments}}
                index = -1;
                return false;
            }
            return this.TryGetValueByHash(obj.GetHashCode(), {{string.Join(", ", getValueParams)}},out index);
        }

""" : "";

            return $$"""

        #region データ取得

{{gameObjectGet}}        /// <summary>
        /// ハッシュコードからすべてのデータを取得します
        /// </summary>
        /// <param name="hashCode">ハッシュコード</param>
        /// <returns>取得に成功した場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetValueByHash(int hashCode{{(outParamsWithIndex.Length > 0 ? ", " : "")}}{{string.Join(", ", outParamsWithIndex)}})
        {
            if (this.TryGetIndexByHash(hashCode, out int dataIndex))
            {
{{valueAssignments}}
                index = dataIndex;
                return true;
            }
{{failureAssignments}}
            index = -1;
            return false;
        }

        /// <summary>
        /// インデックスからすべてのデータを取得します
        /// </summary>
        /// <param name="index">データのインデックス</param>
        /// <returns>取得に成功した場合true</returns>
        public bool TryGetByIndex(int index{{(outParams.Length > 0 ? ", " : "")}}{{string.Join(", ", outParams)}})
        {
            if (index < 0 || index >= this._count)
            {
{{failureAssignments}}
                return false;
            }
{{valueAssignments.Replace("dataIndex", "index")}}
            return true;
        }

        /// <summary>
        /// ハッシュ値から値のインデックスを取得します
        /// </summary>
        /// <param name="hashCode">ハッシュコード</param>
        /// <param name="index">取得されたインデックス</param>
        /// <returns>取得に成功した場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Unity.Burst.BurstCompile]
        public bool TryGetIndexByHash(int hashCode, out int index)
        {
            if (this._isDisposed) { throw new ObjectDisposedException(GetType().Name); }
            int bucketIndex = this.GetBucketIndex(hashCode);
            int entryIndex = this._buckets[bucketIndex];

            while ( entryIndex != -1 )
            {
                ref Entry entry = ref this._entries.ElementAt(entryIndex);

                if ( entry.HashCode == hashCode )
                {
                    index = entry.ValueIndex;
                    return true;
                }

                entryIndex = entry.NextInBucket;
            }

            index = -1;
            return false;
        }

        #endregion
{{individualGetMethodsStruct}}{{individualGetMethodsClass}}{{batchViewMethods}}
""";
        }

        /// <summary>
        /// ユーティリティメソッドのコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>ユーティリティメソッドのコード</returns>
        static string GenerateUtilityMethods(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes, bool generateGameObjectAccessors)
        {
            string lengthResets = string.Join("\n", structTypes.Select(type =>
                $"            this._{ToCamelCase(type.Name)}.Length = 0;"));

            string arrayClears = string.Join("\n", classTypes.Select(type =>
                $"            Array.Clear(this._{ToCamelCase(type.Name)}s, 0, this._count);"));

            string gameObjectContains = generateGameObjectAccessors ? $$"""
        /// <summary>
        /// 指定したGameObjectが存在するか確認します
        /// </summary>
        /// <param name="obj">確認するGameObject</param>
        /// <returns>存在する場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ContainsKey(GameObject obj)
        {
            if ( obj == null )
            {
                return false;
            }

            return this.ContainsKeyByHash(obj.GetHashCode());
        }

""" : "";

            return $$"""

        #region ユーティリティ（生成）

        /// <summary>
        /// すべてのデータをクリアします
        /// </summary>
        public void Clear()
        {
            // バケットをリセット
            this._buckets.AsSpan().Fill(-1);

            // エントリとマッピングをクリア
            this._entries.Clear();
            this._freeEntry.Clear();

            // データをクリア
{{lengthResets}}
{{arrayClears}}

            Array.Clear(this._hashCodes, 0, this._count);
            this._count = 0;
        }

{{gameObjectContains}}        /// <summary>
        /// 指定したハッシュコードが存在するか確認します
        /// </summary>
        /// <param name="hashCode">確認するハッシュコード</param>
        /// <returns>存在する場合true</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ContainsKeyByHash(int hashCode)
        {
            return this.TryGetIndexByHash(hashCode, out int _);
        }

        #endregion

""";
        }

        /// <summary>
        /// 内部メソッドのコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <returns>内部メソッドのコード</returns>
        static string GenerateInternalMethods(INamedTypeSymbol[] structTypes, int referenceColumnCount)
        {
            string layoutCalculations = string.Join("\n", structTypes.Select(type =>
                $"            layout.{type.Name}Offset = ReserveColumn(ref offset, maxCapacity, sizeof({type.ToDisplayString()}));"));

            return $$"""

        #region 内部メソッド

        private static MemoryLayout CalculateMemoryLayout(int maxCapacity)
        {
            if (maxCapacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCapacity), maxCapacity, "Capacity must be positive.");
            }

            MemoryLayout layout = new();
            long offset = 0;
{{layoutCalculations}}
            layout.EntryOffset = ReserveColumn(ref offset, maxCapacity, sizeof(Entry));
            layout.NativeBytes = offset;
            layout.BucketCount = MakePrimeSizeBucket(maxCapacity);
            // バケット、逆引き、再利用スタックの int 配列と、各参照型列のスロット。
            layout.RequiredBytes = checked(offset + (layout.BucketCount + 2L * maxCapacity) * sizeof(int)
                + (long)maxCapacity * {{referenceColumnCount}} * IntPtr.Size);
            return layout;
        }

        private static long ReserveColumn(ref long offset, int capacity, int elementSize)
        {
            long start = offset;
            offset = checked(start + (long)capacity * elementSize + 63L) & ~63L;
            return start;
        }

        // 目標負荷率 2/3。固定長の素数表を使わず初期化時に一度だけ求める。
        private static long MakePrimeSizeBucket(int capacity)
        {
            long target = capacity * 3L / 2;
            if (target <= 2) { return 2; }
            for (long candidate = target | 1L; ; candidate += 2)
            {
                long divisor = 3;
                while (divisor * divisor <= candidate && candidate % divisor != 0) { divisor += 2; }
                if (divisor * divisor > candidate) { return candidate; }
            }
        }

        /// <summary>
        /// バケットインデックスを計算します
        /// </summary>
        /// <param name="hashCode">ハッシュコード</param>
        /// <returns>バケットインデックス</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int GetBucketIndex(int hashCode)
        {
            return (hashCode & 0x7FFFFFFF) % this._buckets.Length;
        }

        /// <summary>
        /// ハッシュテーブルにエントリを登録します
        /// </summary>
        /// <param name="hashCode">ハッシュコード</param>
        /// <param name="dataIndex">データインデックス</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RegisterToHashTable(int hashCode, int dataIndex)
        {
            int bucketIndex = this.GetBucketIndex(hashCode);
            Entry newEntry = new()
            {
                HashCode = hashCode,
                ValueIndex = dataIndex,
                NextInBucket = this._buckets[bucketIndex]
            };
            int newEntryIndex;
            if ( this._freeEntry.TryPop(out newEntryIndex) )
            {
                this._entries[newEntryIndex] = newEntry;
            }
            else
            {
                newEntryIndex = this._entries.Length;
                this._entries.AddNoResize(newEntry);
            }
            this._buckets[bucketIndex] = newEntryIndex;
        }

        /// <summary>
        /// エントリのデータインデックスを更新します
        /// </summary>
        /// <param name="hashCode">ハッシュコード</param>
        /// <param name="newDataIndex">新しいデータインデックス</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Unity.Burst.BurstCompile]
        private void UpdateEntryDataIndex(int hashCode, int newDataIndex)
        {
            int bucketIndex = this.GetBucketIndex(hashCode);
            int entryIndex = this._buckets[bucketIndex];
            while ( entryIndex != -1 )
            {
                ref Entry entry = ref this._entries.ElementAt(entryIndex);
                if ( entry.HashCode == hashCode )
                {
                    entry.ValueIndex = newDataIndex;
                    return;
                }
                entryIndex = entry.NextInBucket;
            }
        }

        /// <summary>
        /// ハッシュテーブルからエントリを削除します
        /// </summary>
        /// <param name="hashCode">削除するハッシュコード</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Unity.Burst.BurstCompile]
        private void RemoveFromHashTable(int hashCode)
        {
            int bucketIndex = this.GetBucketIndex(hashCode);
            int entryIndex = this._buckets[bucketIndex];
            int prevIndex = -1;
            while ( entryIndex != -1 )
            {
                ref Entry entry = ref this._entries.ElementAt(entryIndex);
                if ( entry.HashCode == hashCode )
                {
                    if ( prevIndex == -1 )
                    {
                        this._buckets[bucketIndex] = entry.NextInBucket;
                    }
                    else
                    {
                        ref Entry prevEntry = ref this._entries.ElementAt(prevIndex);
                        prevEntry.NextInBucket = entry.NextInBucket;
                    }
                    this._freeEntry.Push(entryIndex);
                    return;
                }
                prevIndex = entryIndex;
                entryIndex = entry.NextInBucket;
            }
        }

        #endregion

""";
        }

        /// <summary>
        /// リソース解放メソッドのコードを生成します
        /// </summary>
        /// <returns>リソース解放メソッドのコード</returns>
        static string GenerateDisposeMethod(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes)
        {
            string releaseColumns = string.Join("\n", structTypes.Select(type =>
                $"            this._{ToCamelCase(type.Name)} = default;")
                .Concat(classTypes.Select(type =>
                $"            this._{ToCamelCase(type.Name)}s = Array.Empty<{type.ToDisplayString()}?>();")));

            return $$"""

        #region リソース解放

        /// <summary>
        /// リソースを解放します
        /// </summary>
        public partial void Dispose()
        {
            if ( this._isDisposed )
            {
                return;
            }

            // エントリと構造体列は同じ領域を借りている。解放する前に全ビューを切り離す。
            this._isDisposed = true;
            this._count = 0;
            this._entries = default;
{{releaseColumns}}
            this._buckets = Array.Empty<int>();
            this._hashCodes = Array.Empty<int>();
            this._freeEntry.Clear();
            this._freeEntry.TrimExcess();
            if ( this._bulkMemory != null )
            {
                UnsafeUtility.Free(this._bulkMemory, this._allocator);
                this._bulkMemory = null;
            }
        }

        #endregion

""";
        }

        /// <summary>
        /// ForEachデリゲートとメソッドのコードを生成します
        /// </summary>
        /// <param name="structTypes">struct型の配列</param>
        /// <param name="classTypes">class型の配列</param>
        /// <returns>ForEachデリゲートとメソッドのコード</returns>
        static string GenerateForEachMethod(INamedTypeSymbol[] structTypes, INamedTypeSymbol[] classTypes)
        {
            // デリゲートパラメータ: structはref、classはそのまま
            string[] delegateParams = structTypes.Select(type => $"ref {type.ToDisplayString()} {ToCamelCase(type.Name)}")
                .Concat(classTypes.Select(type => $"{type.ToDisplayString()}? {ToCamelCase(type.Name)}"))
                .ToArray();

            // ループ内の呼び出し引数
            string[] callArgs = structTypes.Select(type => $"ref this._{ToCamelCase(type.Name)}.ElementAt(i)")
                .Concat(classTypes.Select(type => $"this._{ToCamelCase(type.Name)}s[i]"))
                .ToArray();

            return $$"""

        #region ForEach

        /// <summary>
        /// 全データ型を引数に取るデリゲート
        /// </summary>
        public delegate void ForEachDelegate({{string.Join(", ", delegateParams)}});

        /// <summary>
        /// 全要素に対してデリゲートを実行します
        /// </summary>
        /// <param name="action">各要素に対して実行するアクション</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ForEach(ForEachDelegate action)
        {
            for (int i = 0; i < this._count; i++)
            {
                action({{string.Join(", ", callArgs)}});
            }
        }

        #endregion

""";
        }

        /// <summary>
        /// 文字列をキャメルケースに変換します
        /// </summary>
        /// <param name="input">変換する文字列</param>
        /// <returns>キャメルケースに変換された文字列</returns>
        static string ToCamelCase(string input)
        {
            if ( string.IsNullOrEmpty(input) )
                return input;
            return char.ToLowerInvariant(input[0]) + input.Substring(1);
        }
    }

    /// <summary>
    /// 診断情報の定義クラス
    /// </summary>
    public static class DiagnosticDescriptors
    {
        const string CATEGORY = "ContainerGenerator";

        /// <summary>
        /// 型配列が空の場合の警告
        /// </summary>
        public static readonly DiagnosticDescriptor EmptyTypeArrays = new(
            id: "CG001",
            title: "Empty type arrays",
            messageFormat: "ContainerSetting attribute for class '{0}' has empty type arrays",
            category: CATEGORY,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);
    }
}
